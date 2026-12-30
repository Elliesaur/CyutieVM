using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Lowering.Terminators;
using CyutieVM.Core.Select.Phi;
using CyutieVM.Core.Select.Registers;

namespace CyutieVM.Core.Generate.Lift;

internal static class ScheduleLift
{
    public static LiftedMethod FromBlocks(
        LoweredMethod lowered,
        GlobalRegisterAllocation allocation,
        Extractor extractor,
        MethodDefinition method,
        int id,
        bool isEntry,
        IHostCallReader hostCalls,
        FaultChains faults,
        MachineCells? machine)
    {
        var order = lowered.Order;
        Dictionary<Block, int> positions = new(ReferenceEqualityComparer.Instance);
        for (var position = 0; position < order.Count; position++)
            positions[order[position]] = position;

        var owed = PendingFinallys.Of(lowered);
        var suspends = Suspends(method);
        var resumes = StateMachineResumption.IsResumption(method);

        var homed = PreservedLocations.Homes(
            lowered,
            allocation,
            owed.Pending.Count == 0
                ? new HashSet<SsaVariable>()
                : CfgCodeGenerator.FinallyMemoryLocals(lowered.Cfg, lowered.Ssa));

        var laid = BuildRegions(lowered, positions, faults, owed);
        var kept = PreservedLocations.Of(lowered, allocation, homed);
        var merged = Merged(lowered);
        var terminators = new TerminatorReader(lowered.Ssa);

        // Edge copy runs are numbered after the blocks. Runs that resume after a finally region are numbered after
        // those.
        var copying = Copying(lowered, order, positions, laid.EnclosingRegions);
        var leaving = Leaving(
            lowered, order, positions, owed, laid, copying.Across, order.Count + copying.Runs.Count);

        var edges = new LiftedEdges(positions, copying.Across, leaving.Across);

        var lifting = new Lifting
        {
            Allocation = allocation,
            Extractor = extractor,
            Terminators = terminators,
            Edges = edges,
            Faults = faults,
            Preserved = kept,
            Homed = homed,
            Merged = merged,
            Regions = laid.Regions
        };

        List<LiftedStretch> stretches = [];
        for (var position = 0; position < order.Count; position++)
        {
            var block = order[position];
            if (!lowered.BlockCodes.TryGetValue(block, out var code))
                throw new MeaningLiftRefusal("A block in the method's order was not lowered.");

            stretches.Add(Stretch(
                lifting, code, block,
                laid.Accepting.TryGetValue(position, out var clause) ? clause : null,
                !laid.Filtering.Contains(position) && laid.EnclosingRegions.TryGetValue(position, out var region)
                    ? region
                    : null,
                laid.Filtering.Contains(position),
                owed.Ending(block) is { } ending
                    ? (laid.PendingRegions[ending], leaving.Returns[ending])
                    : null));
        }

        stretches.AddRange(copying.Runs);
        stretches.AddRange(leaving.Runs);

        return new LiftedMethod
        {
            Id = id,
            Stretches = stretches,
            Regions = laid.Regions,
            Homed = homed,
            StartingEmpty = PreservedLocations.StartingEmpty(lowered, homed),
            Structs = StructLocals(method),
            RegionCells = lowered.RegionCells ?? new Dictionary<int, int>(),
            ZeroInitializedCells = lowered.ZeroInitializedCells,
            IsEntry = isEntry,
            HostCalls = hostCalls,
            Faults = faults,
            Suspends = suspends,
            Resumes = resumes,
            Machine = machine,
            IsTypeInitializer = method is { IsConstructor: true, IsStatic: true },
            Receives = FlatArgumentSlots.ReceivedCount(method),
            HostArguments = FlatArgumentSlots.HostObjectSlots(method),
            ReturnsHostObject = EntryTrampolineRewrite.ReturnsHostObject(method),
            Named = method.FullName
        };
    }

    private static HashSet<SsaVariable> StructLocals(MethodDefinition method)
    {
        HashSet<SsaVariable> structs = [];
        if (method.CilMethodBody is not { } body) return structs;

        for (var at = 0; at < body.LocalVariables.Count; at++)
            if (StructFieldAccess.IsShapedSlotType(body.LocalVariables[at].VariableType))
                structs.Add(new SsaVariable(false, at));

        return structs;
    }

    public static LiftedMethod FromSchedule(
        IReadOnlyList<ENode> schedule,
        IReadOnlyDictionary<EClassId, ENode> choices,
        EGraph.EGraph graph,
        int id,
        bool isEntry,
        IHostCallReader hostCalls,
        FaultChains faults,
        int receives,
        IReadOnlyList<bool>? held = null)
    {
        return new LiftedMethod
        {
            Id = id,
            IsEntry = isEntry,
            HostCalls = hostCalls,
            Faults = faults,
            Receives = receives,
            HostArguments = held ?? [],
            Stretches =
            [
                new LiftedStretch
                {
                    Schedule = schedule,
                    Choices = choices,
                    Graph = graph,
                    Exit = new LiftedExit.Completes(null)
                }
            ]
        };
    }

    private static MethodRegions BuildRegions(
        LoweredMethod lowered, Dictionary<Block, int> positions, FaultChains faults, PendingFinallys owed)
    {
        List<LiftedRegion> laid = [];
        List<EhRegion> owners = [];
        Dictionary<EhRegion, int> firstLaid = new(ReferenceEqualityComparer.Instance);
        Dictionary<int, int> accepting = [];
        Dictionary<int, int> enclosingRegions = [];
        List<int> owing = [];
        HashSet<int> filtering = [];
        Dictionary<int, int> nextClause = [];
        foreach (var region in lowered.Cfg.ExceptionHandlers)
        {
            int? previous = null;
            foreach (var handler in region.Handlers)
            {
                if (!positions.TryGetValue(handler.HandlerEntry, out var receiver))
                    continue;

                var at = laid.Count;
                if (handler.Kind is HandlerKind.Finally)
                {
                    if (owing.Count >= owed.Pending.Count)
                        throw new MeaningLiftRefusal(
                            "The handler table has more finally handlers than the lift found.");

                    laid.Add(new LiftedRegion
                    {
                        Receiver = receiver,
                        Entry = handler.HandlerEntry,
                        Pending = receiver,
                        Enters = positions.TryGetValue(owed.Pending[owing.Count].Enters, out var enters)
                            ? enters
                            : throw new MeaningLiftRefusal(
                                "A finally region is entered at a block that is not in the method's order.")
                    });

                    owing.Add(at);
                    previous = null;
                }
                else
                {
                    accepting[receiver] = NamedFaults.Accepting(handler, faults);
                    int? filter = null;
                    if (handler.FilterBlocks is { Count: > 0 } filterBlocks)
                    {
                        if (!positions.TryGetValue(filterBlocks[0], out var filterRun))
                            throw new MeaningLiftRefusal(
                                "A filter begins at a block that is not in the method's order.");

                        filter = filterRun;
                        foreach (var filterBlock in filterBlocks)
                            if (positions.TryGetValue(filterBlock, out var filterAt))
                                filtering.Add(filterAt);
                    }

                    laid.Add(new LiftedRegion { Receiver = receiver, Entry = handler.HandlerEntry, Filter = filter });
                    if (previous is { } sibling) nextClause[sibling] = at;
                    previous = at;
                }

                owners.Add(region);
                firstLaid.TryAdd(region, at);
            }
        }

        // Each run belongs to the innermost region that protects its block. A fault raised in a handler goes to the
        // next region out.
        foreach (var (block, position) in positions)
            if (Nearest(lowered.Cfg.Protecting(block), firstLaid) is { } around)
                enclosingRegions[position] = around;

        // A fault that a clause does not accept goes to the next clause over the same extent first.
        for (var at = 0; at < laid.Count; at++)
        {
            var innermost = Nearest(owners[at].Parent, firstLaid);
            int? walksTo = nextClause.TryGetValue(at, out var next) ? next : innermost;
            if (walksTo is not { } enclosing)
                continue;

            laid[at] = new LiftedRegion
            {
                Receiver = laid[at].Receiver,
                Entry = laid[at].Entry,
                Enclosing = enclosing,
                Pending = laid[at].Pending,
                Enters = laid[at].Enters,
                Filter = laid[at].Filter
            };
        }

        return new MethodRegions
        {
            Regions = laid,
            Accepting = accepting,
            EnclosingRegions = enclosingRegions,
            PendingRegions = owing,
            Filtering = filtering
        };
    }

    private static int? Nearest(EhRegion? region, Dictionary<EhRegion, int> firstLaid)
    {
        for (; region is not null; region = region.Parent)
            if (firstLaid.TryGetValue(region, out var at))
                return at;

        return null;
    }

    private static (IReadOnlyList<LiftedStretch> Runs,
        IReadOnlyDictionary<(Block From, Block To), int> Across,
        IReadOnlyList<IReadOnlyList<int>> Returns) Leaving(
            LoweredMethod lowered,
            IReadOnlyList<Block> order,
            Dictionary<Block, int> positions,
            PendingFinallys owed,
            MethodRegions laid,
            IReadOnlyDictionary<(Block From, Block To), int> copies,
            int first)
    {
        List<LiftedStretch> runs = [];
        Dictionary<(Block From, Block To), int> across = [];
        List<IReadOnlyList<int>> returns = [];
        foreach (var _ in owed.Pending) returns.Add(new List<int>());
        if (owed.Pending.Count == 0) return (runs, across, returns);

        for (var position = 0; position < order.Count; position++)
        {
            var block = order[position];
            if (!lowered.BlockCodes.ContainsKey(block))
                continue;

            foreach (var successor in block.Successors)
            {
                if (!positions.TryGetValue(successor, out var reached)
                    || across.ContainsKey((block, successor)))
                    continue;

                var leaves = owed.Leaving(block, successor);
                if (leaves.Count == 0)
                    continue;

                // Builds from the outermost region inward because each run needs the number of the next one.
                var comes = copies.TryGetValue((block, successor), out var copied) ? copied : reached;
                for (var step = leaves.Count - 1; step >= 0; step--)
                {
                    var region = laid.PendingRegions[leaves[step]];
                    var tokens = (List<int>)returns[leaves[step]];
                    var token = tokens.Count;
                    tokens.Add(comes);
                    comes = first + runs.Count;
                    runs.Add(new LiftedStretch
                    {
                        Resumes = (region, token),
                        Exit = new LiftedExit.Goes(
                            laid.Regions[region].Pending
                            ?? throw new MeaningLiftRefusal(
                                "A finally region has no required run."))
                    });
                }

                across[(block, successor)] = comes;
            }
        }

        return (runs, across, returns);
    }

    private static (IReadOnlyList<LiftedStretch> Runs,
        IReadOnlyDictionary<(Block From, Block To), int> Across) Copying(
            LoweredMethod lowered,
            IReadOnlyList<Block> order,
            Dictionary<Block, int> positions,
            IReadOnlyDictionary<int, int> enclosingRegions)
    {
        List<LiftedStretch> runs = [];
        Dictionary<(Block From, Block To), int> across = [];
        for (var position = 0; position < order.Count; position++)
        {
            var block = order[position];
            if (!lowered.BlockCodes.ContainsKey(block))
                continue;

            foreach (var successor in block.Successors)
            {
                if (!positions.TryGetValue(successor, out var reached)
                    || across.ContainsKey((block, successor)))
                    continue;

                var copies = PhiResolver.EdgeCopies(block, successor, lowered.Ssa);
                if (copies.Count == 0)
                    continue;

                across[(block, successor)] = order.Count + runs.Count;
                runs.Add(new LiftedStretch
                {
                    Copies = copies,
                    Exit = new LiftedExit.Goes(reached),
                    EnclosingRegion = enclosingRegions.TryGetValue(position, out var region) ? region : null
                });
            }
        }

        return (runs, across);
    }

    private static LiftedStretch Stretch(
        Lifting lifting,
        BlockCode code,
        Block block,
        int? accepting,
        int? enclosingRegions,
        bool filtering,
        (int Region, IReadOnlyList<int> Returns)? owing)
    {
        code.Graph.Rebuild();
        var roots = BlockRoots.ForExtraction(code);
        var choices = lifting.Extractor.ExtractMulti(code.Graph, roots);

        // The schedule looks up roots by canonical class. Merged classes must be canonicalized first.
        List<EClassId> canonical = [];
        foreach (var root in roots)
            canonical.Add(code.Graph.Find(root));

        var schedule = new Scheduler().ScheduleMulti(choices, canonical, [], canonical[0]);

        return new LiftedStretch
        {
            Schedule = schedule,
            Choices = choices,
            Graph = code.Graph,
            Arrives = Known(code.Graph, choices, code.Inputs),
            Leaves = Outliving(
                code.Graph, choices, code.Outputs, lifting.Allocation.LiveOut(block), lifting.Homed,
                lifting.Merged),
            Preserved = lifting.Preserved.Entering(block),
            Exit = Exit(code, block, choices, lifting.Terminators, lifting.Edges, lifting.Faults, owing),
            Accepting = accepting,
            EnclosingRegion = enclosingRegions,
            Accepted = enclosingRegions is { } region ? lifting.Regions[region].Receiver : null,
            Filtering = filtering
        };
    }

    private static IReadOnlyDictionary<SsaValue, EClassId> Known(
        EGraph.EGraph graph,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<SsaValue, EClassId> shared)
    {
        Dictionary<SsaValue, EClassId> known = [];
        foreach (var (value, eclass) in shared)
            if (choices.ContainsKey(graph.Find(eclass)))
                known[value] = eclass;

        return known;
    }

    private static IReadOnlyDictionary<SsaValue, EClassId> Outliving(
        EGraph.EGraph graph,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<SsaValue, EClassId> outputs,
        IReadOnlySet<SsaValue> live,
        IReadOnlySet<SsaVariable> homed,
        IReadOnlySet<SsaValue> merged)
    {
        Dictionary<SsaValue, EClassId> outliving = [];
        foreach (var (value, eclass) in outputs)
            if ((live.Contains(value)
                 || (homed.Contains(value.Variable) && (!value.IsEntry || merged.Contains(value))))
                && choices.ContainsKey(graph.Find(eclass)))
                outliving[value] = eclass;

        return outliving;
    }

    private static IReadOnlySet<SsaValue> Merged(LoweredMethod lowered)
    {
        HashSet<SsaValue> merged = [];
        foreach (var code in lowered.BlockCodes.Values)
            merged.UnionWith(code.Inputs.Keys);

        foreach (var phi in lowered.Ssa.Phis)
        foreach (var (_, incoming) in phi.Sources)
            merged.Add(incoming);

        return merged;
    }

    private static LiftedExit Exit(
        BlockCode code,
        Block block,
        IReadOnlyDictionary<EClassId, ENode> choices,
        TerminatorReader terminators,
        LiftedEdges edges,
        FaultChains faults,
        (int Region, IReadOnlyList<int> Returns)? owing)
    {
        // A run that no edge leaving its region reaches only runs during unwinding. It needs no return tokens.
        if (owing is { } ends) return new LiftedExit.Leaves(ends.Region, ends.Returns);

        switch (code.Terminator)
        {
            case BlockTerminator.Transfers:
                throw new MeaningLiftRefusal("A method that passes its frame to another method is not supported.");
            case BlockTerminator.Rethrows:
                throw new MeaningLiftRefusal(
                    "A run rethrows the fault it is handling and no operation of the program refers to that fault.");
            case BlockTerminator.Raises { Thrown: null, Value: null }:
                throw new MeaningLiftRefusal(
                    "A run raises an object of unknown type that is not a value of the run. The fault cannot be "
                    + "named.");
            case BlockTerminator.Raises raises:
                return new LiftedExit.Raises(
                    raises.Thrown is { } thrown ? NamedFaults.Raising(thrown, faults) : null,
                    raises.Value);
            case BlockTerminator.Returns returns:
                return new LiftedExit.Completes(returns.Value);
            case BlockTerminator.Switches switches:
                return Chooses(code, block, terminators, edges, switches.Index);
            case BlockTerminator.FallsThrough when block.Successors.Count == 1:
                return new LiftedExit.Goes(edges.Across(block, block.Successors[0]));
            // A switch whose cases and default reach only two blocks is still a choice by index.
            case BlockTerminator.FallsThrough when block.Successors.Count == 2:
                return terminators.ReadSwitchTargets(block) is null
                    ? Branch(code, block, choices, terminators, edges)
                    : Chooses(code, block, terminators, edges);
            case BlockTerminator.FallsThrough when block.Successors.Count > 2:
                return Chooses(code, block, terminators, edges);
            default:
                throw new MeaningLiftRefusal(
                    $"A block with {block.Successors.Count} successors has no recognized terminator.");
        }
    }

    private static LiftedExit Chooses(
        BlockCode code,
        Block block,
        TerminatorReader terminators,
        LiftedEdges edges,
        EClassId? index = null)
    {
        var targets = terminators.ReadSwitchTargets(block)
                      ?? throw new MeaningLiftRefusal("A multiway block has no case list.");
        var read = index is { } stated
            ? new ExitValue.Local(stated)
            : Reads(
                code,
                terminators.ReadSwitch(block, code, static _ => true)?.Index
                ?? throw new MeaningLiftRefusal("A multiway block has no index the lift can read."));

        List<int> cases = [];
        foreach (var target in targets.CaseTargets)
            cases.Add(edges.Across(block, target));

        return new LiftedExit.Chooses(read, cases, edges.Across(block, targets.DefaultTarget));
    }

    private static LiftedExit Branch(
        BlockCode code,
        Block block,
        IReadOnlyDictionary<EClassId, ENode> choices,
        TerminatorReader terminators,
        LiftedEdges edges)
    {
        var conditional = terminators.ReadConditional(block, code, choices)
                          ?? throw new MeaningLiftRefusal(
                              "A two-way block has no condition the lift can read.");

        // The extracted comparison may have the opposite sense to the terminator reader's. The two outcomes are then
        // swapped.
        if (conditional.Compare is { } compared
            && choices.TryGetValue(code.Graph.Find(compared.Comparison), out var node))
        {
            var holds = BranchSenses.Of(node.Aux) == compared.Sense;

            return new LiftedExit.Branches(
                new ExitValue.Local(compared.Comparison),
                edges.Across(block, holds ? conditional.WhenTrue : conditional.WhenFalse),
                edges.Across(block, holds ? conditional.WhenFalse : conditional.WhenTrue));
        }

        var condition = conditional.Condition
                        ?? throw new MeaningLiftRefusal("A two-way block has neither a condition value nor a comparison.");

        return new LiftedExit.Branches(
            Reads(code, condition),
            edges.Across(block, conditional.WhenTrue),
            edges.Across(block, conditional.WhenFalse));
    }

    private static ExitValue Reads(BlockCode code, SsaValue value)
    {
        return Holding(code, value) is { } held ? new ExitValue.Local(held) : new ExitValue.Arriving(value);
    }

    private static EClassId? Holding(BlockCode code, SsaValue value)
    {
        if (code.Outputs.TryGetValue(value, out var defined))
            return defined;

        return code.Inputs.TryGetValue(value, out var arrived) ? arrived : null;
    }

    private static bool Suspends(MethodDefinition method)
    {
        // Detected by shape because names are chosen before bodies are compiled.
        if (method.DeclaringType is not { } owner || method.IsStatic
            || method.Parameters.Count != 0
            || method.Signature?.ReturnType.ElementType != ElementType.Void)
            return false;

        foreach (var implemented in owner.Interfaces)
            if (implemented.Interface?.Name?.ToString() == "IAsyncStateMachine")
                return true;

        return false;
    }

    private sealed class Lifting
    {
        public required GlobalRegisterAllocation Allocation { get; init; }

        public required Extractor Extractor { get; init; }

        public required TerminatorReader Terminators { get; init; }

        public required LiftedEdges Edges { get; init; }

        public required FaultChains Faults { get; init; }

        public required PreservedLocations Preserved { get; init; }

        public required IReadOnlySet<SsaVariable> Homed { get; init; }

        public required IReadOnlySet<SsaValue> Merged { get; init; }

        public required IReadOnlyList<LiftedRegion> Regions { get; init; }
    }
}
