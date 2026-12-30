using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Phi;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>Assembles a meaning program from runs of scheduled nodes. It names no cell, register or offset.</summary>
internal sealed partial class MeaningAssembler
{
    private const int WordBits = 64;

    private const int UnwoundToken = -1;

    private static readonly MeaningType Word = new(WordBits, true, false, false);

    private readonly List<Draft> _drafts = [];
    private readonly List<int> _values = [];
    private readonly Dictionary<SsaVariable, MeaningValue> _homes = [];
    private readonly HashSet<MeaningValue> _homeValues = [];
    private readonly Dictionary<int, MeaningValue[]> _holds = [];
    private readonly Dictionary<int, MeaningValue> _received = [];

    // Maps each parameter's arriving version to the position the activation receives it at.
    private readonly Dictionary<SsaValue, int> _arriving = [];
    private readonly Dictionary<int, MeaningValue> _resumes = [];
    private readonly Dictionary<SsaValue, MeaningValue> _shared = [];
    private readonly Dictionary<int, MeaningValue> _slots = [];
    private readonly Dictionary<ENode, MeaningValue> _constants = [];
    private readonly List<int> _start = [];
    private readonly List<List<(ENode Node, MeaningValue Destination, MeaningValue Source)>> _taken = [];
    private readonly HashSet<MeaningValue> _written = [];
    private IReadOnlySet<SsaVariable> _homed = new HashSet<SsaVariable>();
    private IReadOnlySet<SsaVariable> _structs = new HashSet<SsaVariable>();
    private IHostCallReader? _hostCalls;
    private FaultChains _faults = FaultChains.Raised;
    private AddressedSlots _pointed = AddressedSlots.None;
    private int _entered;
    private int _next;
    private int? _region;
    private bool _filtering;
    private bool _stops;

    private IHostCallReader HostCalls =>
        _hostCalls ?? throw new InvalidOperationException("No method is being assembled and no host call can be read.");

    public MeaningProgram Assemble(LiftedMethod method)
    {
        _entered = method.Id;
        _hostCalls = method.HostCalls;
        _faults = method.Faults;
        _homed = method.Homed;
        _structs = method.Structs;
        _pointed = AddressedSlotsOf(method);

        // Create every value shared by two runs before building any run. A terminator may read one from another run.
        List<Dictionary<ENode, MeaningValue>> bound = [];
        for (var stretch = 0; stretch < method.Stretches.Count; stretch++)
        {
            Dictionary<ENode, MeaningValue> values = [];
            _taken.Add([]);
            _deferred.Add([]);
            Join(stretch, method.Stretches[stretch], method.Stretches[stretch].Arrives, values);
            Join(stretch, method.Stretches[stretch], method.Stretches[stretch].Leaves, values);
            Deferring(stretch, method.Stretches[stretch], values);
            bound.Add(values);
        }

        for (var stretch = 0; stretch < method.Stretches.Count; stretch++)
            Lay(method, stretch, bound[stretch]);

        MoveEntryFirst(method);

        var received = Received(method.Receives);
        var program = new MeaningProgram
        {
            Named = method.Named,
            Id = method.Id,
            Operations = Decoded(method),
            Regions = BuildRegions(method),
            Parameters = received,
            Shared = received.Count - _received.Count,
            Result = FindSingleResult(),
            Suspends = method.Suspends || method.Resumes || _stops,
            Machine = method.Machine,
            IsTypeInitializer = method.IsTypeInitializer,
            IsEntry = method.IsEntry,
            HostArguments = method.HostArguments,
            ReturnsHostObject = method.ReturnsHostObject,
            AddressedPositions = _pointed.RunLength
        };

        program.AssertFormFree();

        return program;
    }

    private void Lay(LiftedMethod method, int index, Dictionary<ENode, MeaningValue> values)
    {
        var stretch = method.Stretches[index];
        _start.Add(_drafts.Count);
        _region = stretch.EnclosingRegion;
        _filtering = stretch.Filtering;

        // A receiver takes the 64-bit carrier of the fault. The fault object belongs to the host and no location of
        // this engine stores it.
        if (stretch.Accepting is { } clause)
            Add(index, new Draft
            {
                Effect = MeaningEffect.Accept,
                Operands = [Named(clause)],
                Result = NewValue(LifetimeClass.Activation, Word)
            });

        if (index == 0)
        {
            Unwound(method);
            Clear(method);
        }

        Holding(index, method);
        WritePreserved(index, stretch);
        Entering(index, method);

        if (stretch.Resumes is { } resumes)
            Add(index, new Draft
            {
                Effect = MeaningEffect.Write,
                Operands = [Counted(resumes.Token)],
                Result = Resumed(resumes.Region)
            });

        // A copy into a home waits for the run's last read of the version it replaces. Other copies follow the node
        // they copy. A copy of an unscheduled node comes first.
        HashSet<ENode> written = new(stretch.Schedule);
        List<(ENode Node, MeaningValue Destination, MeaningValue Source)> following = [];
        foreach (var copy in _taken[index])
            if (_homeValues.Contains(copy.Destination))
                _deferred[index].Add(new Deferral(copy.Source, copy.Destination, Arrived: true));
            else if (written.Contains(copy.Node))
                following.Add(copy);
            else
                Add(index,
                    new Draft { Effect = MeaningEffect.Write, Operands = [copy.Source], Result = copy.Destination });

        _taken[index] = following;

        var promoted = PromotedAcrossActivation(stretch);
        for (var position = 0; position < stretch.Schedule.Count; position++)
        {
            Write(index, stretch, stretch.Schedule[position], values, promoted.Contains(position));
            Taken(index, stretch.Schedule[position]);
        }

        Deferred(index, stretch, values);
        Copied(index, stretch);
        Close(index, stretch, values);
        _values.Add(_drafts.Count - _start[index]);
    }

    private void Join(
        int index,
        LiftedStretch stretch,
        IReadOnlyDictionary<SsaValue, EClassId> shared,
        Dictionary<ENode, MeaningValue> values)
    {
        foreach (var (value, eclass) in shared)
        {
            var node = NodeOf(stretch, eclass);
            if (value.IsEntry && node.Op is ENodeOp.Param) _arriving.TryAdd(value, node.Aux);

            if (values.TryGetValue(node, out var already))
            {
                // A run laid out before this one may read the value and has given it a location that must be written.
                if (!_shared.TryGetValue(value, out var placed))
                    _shared[value] = Current(index, node, value, already);
                else if (placed != already)
                    Takes(index, node, placed, already);

                continue;
            }

            if (!_shared.TryGetValue(value, out var held))
            {
                held = Homed(value, node);
                _shared[value] = held;
            }

            values[node] = held;
        }
    }

    private MeaningValue Current(int index, ENode node, SsaValue value, MeaningValue already)
    {
        if (_homed.Contains(value.Variable))
        {
            var home = Homed(value, node);
            if (home != already) Takes(index, node, home, already);

            return home;
        }

        if (!_homeValues.Contains(already)) return already;

        var current = NewValue(LifetimeClass.Activation, already.Type);
        Takes(index, node, current, already);

        return current;
    }

    private void Takes(int index, ENode node, MeaningValue destination, MeaningValue source)
    {
        _taken[index].Add((node, destination, source));
    }

    private void Taken(int index, ENode node)
    {
        foreach (var (current, destination, source) in _taken[index])
            if (current.Equals(node))
                Add(index, new Draft
                {
                    Effect = MeaningEffect.Write, Operands = [source], Result = destination
                });
    }

    private MeaningValue Homed(SsaValue value, ENode node)
    {
        if (!_homed.Contains(value.Variable))
            return NewValue(LifetimeClass.Activation, TypeOf(node));

        if (_homes.TryGetValue(value.Variable, out var home))
            return home;

        home = NewValue(LifetimeClass.Activation, TypeOf(node));
        _homes[value.Variable] = home;
        _homeValues.Add(home);

        return home;
    }

    private MeaningValue Resumed(int region)
    {
        if (_resumes.TryGetValue(region, out var held))
            return held;

        return _resumes[region] = NewValue(LifetimeClass.Activation, Word);
    }

    private MeaningValue[] FaultParts(int region)
    {
        if (_holds.TryGetValue(region, out var held))
            return held;

        held = new MeaningValue[Enum.GetValues<FaultPart>().Length];
        for (var part = 0; part < held.Length; part++) held[part] = NewValue(LifetimeClass.Activation, Word);

        return _holds[region] = held;
    }

    // A fault raised and taken inside this run would replace the one that unwound into it. The run saves that fault
    // from its first operation until its leave raises it again.
    private void Holding(int index, LiftedMethod method)
    {
        for (var region = 0; region < method.Regions.Count; region++)
        {
            if (method.Regions[region].Pending != index) continue;

            var entered = NewValue(LifetimeClass.Activation, MeaningType.Flag);
            Add(index, new Draft
            {
                Effect = MeaningEffect.Compare,
                Operands = [Resumed(region), Counted(UnwoundToken)],
                Result = entered,
                Relation = MeaningRelation.Equal
            });

            var held = FaultParts(region);
            foreach (var part in Enum.GetValues<FaultPart>())
                Add(index, new Draft
                {
                    Effect = MeaningEffect.Hold,
                    Operands = [entered, Counted((int)part)],
                    Result = held[(int)part],
                    EnclosingRegion = region
                });
        }
    }

    private void Unwound(LiftedMethod method)
    {
        for (var region = 0; region < method.Regions.Count; region++)
            if (method.Regions[region].Pending is not null)
                Add(0, new Draft
                {
                    Effect = MeaningEffect.Write, Operands = [Counted(UnwoundToken)], Result = Resumed(region)
                });
    }

    // A local starts as zero but its place may contain an old value.
    private void Clear(LiftedMethod method)
    {
        var written = method.Stretches.SelectMany(stretch => stretch.Leaves.Keys).ToHashSet();
        var shared = method.Stretches.SelectMany(stretch => stretch.Arrives.Keys)
            .Where(value => value.IsEntry && !value.Variable.IsParameter && !written.Contains(value))
            .Distinct()
            .OrderBy(value => value.Id)
            .Select(value => _shared[value]);
        var homes = method.StartingEmpty.OrderBy(variable => variable.Index)
            .Where(_homes.ContainsKey)
            .Select(variable => _homes[variable]);
        var cells = method.ZeroInitializedCells.Where(cell => ReadsFirst(method, cell)).Order().Select(GetSlot);
        foreach (var place in homes.Concat(shared).Concat(cells).Distinct())
            Add(0, new Draft { Effect = MeaningEffect.Write, Operands = [Nothing(place.Type)], Result = place });

        // A cell whose slot has its address passed on must be cleared through that address.
        foreach (var cell in method.ZeroInitializedCells.Order())
            if (_pointed.SlotReaching(cell) is { } slot && !StoresFirst(method.Stretches[0], slot, cell - slot))
                Add(0, new Draft
                {
                    Effect = MeaningEffect.Write,
                    Operands =
                    [
                        MeaningValue.Addressing(_next++, Word, _pointed.At(slot)!.Value + cell - slot), Nothing(Word)
                    ]
                });
    }

    private static bool StoresFirst(LiftedStretch stretch, int slot, int displacement)
    {
        foreach (var node in stretch.Schedule)
            for (var child = 0; child < Valued(node); child++)
            {
                if (NodeOf(stretch, node.Children[child]) is not { Op: ENodeOp.FrameAddr } address
                    || address.Aux != slot)
                    continue;

                // An access refers to one cell of the slot but a passed address may reach any of them.
                if (child > 0 || node.Op is not (ENodeOp.Load or ENodeOp.Store)) return false;
                if (node.Aux == displacement) return node.Op is ENodeOp.Store;
            }

        return false;
    }

    // The first run is on every path. A cell it stores to before reading needs no clearing.
    private bool ReadsFirst(LiftedMethod method, int cell)
    {
        foreach (var node in method.Stretches[0].Schedule)
            if (SlotOf(method.Stretches[0], node) == cell)
                return node.Op is ENodeOp.Load;

        return method.Stretches.Any(stretch => stretch.Schedule.Any(node => SlotOf(stretch, node) == cell));
    }

    private void Entering(int index, LiftedMethod method)
    {
        for (var region = 0; region < method.Regions.Count; region++)
            if (method.Regions[region].Pending is not null && method.Regions[region].Enters == index)
                Add(index, new Draft { Effect = MeaningEffect.Enter, EnclosingRegion = region });
    }

    private void Write(
        int index,
        LiftedStretch stretch,
        ENode node,
        Dictionary<ENode, MeaningValue> values,
        bool promoted)
    {
        if (SlotOf(stretch, node) is { } slot)
        {
            Accessed(index, stretch, node, values, slot, promoted);

            return;
        }

        var meaning = MeaningOperators.Of(node.Op);
        switch (meaning.Shape)
        {
            case OperatorShape.Orders:
                return;
            case OperatorShape.Names:
                Bind(index, node, values, Naming(node.Aux));

                return;
            // Only an address that is passed on needs a value.
            case OperatorShape.Addresses:
                if (_pointed.Addresses(node.Aux))
                    Bind(index, node, values, Pointing(node));

                return;
            case OperatorShape.Refused:
                throw new MeaningLiftRefusal($"The operator {node.Op} has no meaning this engine states.");
            case OperatorShape.Constant:
                Bind(index, node, values, Constant(node));

                return;
            case OperatorShape.Parameter:
                Bind(index, node, values, Receives(node.Aux, TypeOf(node)));

                return;
            case OperatorShape.Arrives:
                if (!values.ContainsKey(node))
                    throw new MeaningLiftRefusal(
                        "A value another run defines reached this one under no shared identity.");

                return;
            case OperatorShape.Aliases:
                Bind(index, node, values, Operands(stretch, node, values, out _)[0]);

                return;
            case OperatorShape.Guarded:
                Guard(index, stretch, node, values);

                return;
            case OperatorShape.Raises:
                Conditionally(index, stretch, node, values);

                return;
            case OperatorShape.Divided:
                Divided(index, stretch, node, values, meaning, promoted);

                return;
            case OperatorShape.Overflows:
                Overflowing(index, stretch, node, values, meaning, promoted);

                return;
            case OperatorShape.Direct:
            case OperatorShape.Checked:
                Operation(index, stretch, node, values, meaning, promoted);

                return;
            default:
                throw new MeaningLiftRefusal($"The shape {meaning.Shape} has no operation.");
        }
    }

    private void Bind(int index, ENode node, Dictionary<ENode, MeaningValue> values, MeaningValue held)
    {
        if (!values.TryGetValue(node, out var shared))
        {
            values[node] = held;

            return;
        }

        if (shared == held)
            return;

        Add(index, new Draft { Effect = MeaningEffect.Write, Operands = [held], Result = shared });
    }

    private void Operation(
        int index,
        LiftedStretch stretch,
        ENode node,
        Dictionary<ENode, MeaningValue> values,
        OperatorMeaning meaning,
        bool promoted)
    {
        var operands = Operands(stretch, node, values, out var callee);

        if (node.Op is ENodeOp.Load or ENodeOp.Store && node.Aux != 0)
            operands = Moved(index, operands, node.Aux);

        if (node.Op is ENodeOp.Load && operands.Count != 1 || node.Op is ENodeOp.Store && operands.Count != 2)
            throw new MeaningLiftRefusal(
                $"An access of {operands.Count} operands was found but a load reads one address and a store reads an "
                + "address and a value. One of the operands is a program's own position and not a value.");

        var faults = meaning.Shape is OperatorShape.Checked;
        var effect = meaning.Effect
                     ?? throw new MeaningLiftRefusal($"The operator {node.Op} became an operation of no effect.");

        var hostCall = effect is MeaningEffect.Cross ? HostCallName(node) : null;
        if (hostCall is not null && MeaningOperators.CrossedAs(Routine(hostCall)) is { } published)
        {
            effect = published;

            // A suspension keeps its host call because that call gives the host the stand-in to resume through.
            hostCall = published is MeaningEffect.Suspend ? hostCall : null;
            faults = false;
        }

        // A requirement's reader is not the host. This check must run after the published effect has replaced the host
        // call.
        if (effect is MeaningEffect.Cross)
            foreach (var operand in operands)
                if (operand.Addressed is not null)
                    throw new MeaningLiftRefusal(
                        "A host call passes the address of this method's own storage. The host reads a pointer of its "
                        + "own and a position in an activation's run is not one.");

        // Both directions of a service share one host call number. The operands at the site show which direction it is.
        var directed = hostCall is null ? null : Boundaries.Directed(hostCall, operands);
        if (directed is not null) hostCall = directed;

        // The operation records a host-owned result too because a value shared by two runs keeps the type it was
        // created with.
        var returnsReference = hostCall is not null
                                && (directed is null
                                    ? HostCalls.ReturnsReference(node.Aux)
                                    : Boundaries.ReturnsHostObject(directed));
        var resultType = returnsReference ? MeaningType.Reference : TypeOf(node);

        var passed = hostCall is null
            ? null
            : directed is null
                ? HostCalls.HostObjectFlags(node.Aux, operands)
                : Boundaries.GetHostObjectFlags(directed);

        var told = hostCall is not null && directed is null ? HostCalls.GetLocationReferences(node.Aux) : null;

        MeaningValue? result = null;
        if (effect is not (MeaningEffect.Write or MeaningEffect.Return) && !values.TryGetValue(node, out result))
        {
            result = NewValue(promoted ? LifetimeClass.Activation : LifetimeClass.Temporary, resultType);
            values[node] = result;
        }

        Add(index, new Draft
        {
            Effect = effect,
            Operands = operands,
            Result = result,
            Callee = effect is MeaningEffect.Invoke ? callee : null,
            EnteredBy = effect is MeaningEffect.Invoke && callee is null ? Names(operands) : null,
            Relation = effect is MeaningEffect.Compare
                ? MeaningOperators.RelationOf(BranchSenses.Of(node.Aux))
                : null,
            ConvertsTo = effect is MeaningEffect.Convert ? resultType : null,
            ReadsSigned = meaning.ReadsSigned,
            HostCall = hostCall,
            HostObjectArguments = passed,
            ReturnsHostObject = hostCall is null ? null : returnsReference,
            LocationArguments = told?.Words,
            ResultNamesLocation = told?.ReturnsHostObject ?? false,

            // A host member given a state machine runs it before returning. It gets a stand-in whose resumption enters
            // the machine's own program.
            Enters = effect is MeaningEffect.Cross && hostCall is not null && directed is null
                ? HostCalls.Entering(node.Aux)
                : null,
            CanFault = faults,
            Handler = faults ? stretch.Accepted : null,

            // A suspension refers to the program that stopped. Its own state decides where it resumes.
            Resumption = effect is MeaningEffect.Suspend ? _entered : null
        });

        if (effect is MeaningEffect.Suspend)
            _stops = true;
    }

    private int? SlotOf(LiftedStretch stretch, ENode node)
    {
        if (node.Op is not (ENodeOp.Load or ENodeOp.Store) || node.Children.Length == 0)
            return null;

        var addressed = NodeOf(stretch, node.Children[0]);

        return addressed.Op is ENodeOp.FrameAddr && !_pointed.Addresses(addressed.Aux)
            ? addressed.Aux + node.Aux
            : null;
    }

    private void Accessed(
        int index,
        LiftedStretch stretch,
        ENode node,
        Dictionary<ENode, MeaningValue> values,
        int slot,
        bool promoted)
    {
        var held = GetSlot(slot);
        if (node.Op is ENodeOp.Store)
        {
            Add(index, new Draft
            {
                Effect = MeaningEffect.Write, Operands = [Stored(stretch, node, values)], Result = held
            });

            return;
        }

        if (!values.TryGetValue(node, out var read))
        {
            read = NewValue(promoted ? LifetimeClass.Activation : LifetimeClass.Temporary, TypeOf(node));
            values[node] = read;
        }

        Add(index, new Draft { Effect = MeaningEffect.Write, Operands = [held], Result = read });
    }

    private MeaningValue GetSlot(int slot)
    {
        if (_slots.TryGetValue(slot, out var held))
            return held;

        held = NewValue(LifetimeClass.Activation, Word);
        _slots[slot] = held;

        return held;
    }

    private static MeaningValue Stored(
        LiftedStretch stretch, ENode node, Dictionary<ENode, MeaningValue> values)
    {
        if (node.Children.Length < 2)
            throw new MeaningLiftRefusal("A store writes to a slot and this one has none.");

        var read = NodeOf(stretch, node.Children[1]);
        if (MeaningOperators.Of(read.Op).Shape is not (OperatorShape.Constant or OperatorShape.Parameter
                or OperatorShape.Arrives or OperatorShape.Aliases or OperatorShape.Guarded
                or OperatorShape.Direct or OperatorShape.Checked or OperatorShape.Divided
                or OperatorShape.Overflows))
            throw new MeaningLiftRefusal($"A store writes {read.Op} to a slot but that has no value.");

        return values.TryGetValue(read, out var held)
            ? held
            : throw new MeaningLiftRefusal($"The value current for {read.Op} was read before anything defined it.");
    }

    private IReadOnlyList<MeaningValue> Moved(int index, IReadOnlyList<MeaningValue> operands, int offset)
    {
        if (operands.Count == 0)
            throw new MeaningLiftRefusal("An access at a displacement reads an address and this one reads none.");

        var moved = NewValue(LifetimeClass.Temporary, Word);
        Add(index, new Draft
        {
            Effect = MeaningEffect.Add, Operands = [operands[0], Displaced(offset)], Result = moved
        });

        return [moved, .. operands.Skip(1)];
    }

    private void Guard(int index, LiftedStretch stretch, ENode node, Dictionary<ENode, MeaningValue> values)
    {
        var operands = Operands(stretch, node, values, out _);
        if (operands.Count == 0)
            throw new MeaningLiftRefusal($"The guard {node.Op} checks nothing and produces nothing.");

        var (skipped, raises) = node.Op switch
        {
            ENodeOp.NullCheck => (
                Related(index, MeaningRelation.Equal, operands[0], Nothing(operands[0].Type)),
                SynthesizedFault.NullReference),
            ENodeOp.BoundsCheck when operands.Count >= 2 => (
                Related(index, MeaningRelation.GreaterOrEqual, operands[0], operands[1]),
                SynthesizedFault.IndexOutOfRange),
            ENodeOp.CastCheck => (Distinguished(index, node, operands[0]), SynthesizedFault.InvalidCast),
            _ => throw new MeaningLiftRefusal($"The guard {node.Op} has no check over its operands.")
        };

        Add(index, new Draft
        {
            Effect = MeaningEffect.Raise,
            Operands = [Named(NamedFaults.Raised(raises, _faults))],
            CanFault = true,
            Handler = stretch.Accepted,
            Edges = skipped
        });

        Bind(index, node, values, operands[0]);
    }

    private IReadOnlyList<Edge> Related(
        int index, MeaningRelation relation, MeaningValue read, MeaningValue against, bool readsSigned = false)
    {
        return [new Edge(0, true, Flagged(index, relation, read, against, readsSigned), false)];
    }

    private MeaningValue Flagged(
        int index, MeaningRelation relation, MeaningValue read, MeaningValue against, bool readsSigned)
    {
        var flag = NewValue(LifetimeClass.Temporary, MeaningType.Flag);
        Add(index, new Draft
        {
            Effect = MeaningEffect.Compare,
            Operands = [read, against],
            Result = flag,
            Relation = relation,
            ReadsSigned = readsSigned
        });

        return flag;
    }

    private IReadOnlyList<Edge> Distinguished(int index, ENode node, MeaningValue reference)
    {
        var nothing = NewValue(LifetimeClass.Temporary, MeaningType.Flag);
        Add(index, new Draft
        {
            Effect = MeaningEffect.Compare,
            Operands = [reference, Nothing(reference.Type)],
            Result = nothing,
            Relation = MeaningRelation.Equal
        });

        var at = node.Aux == 0 ? reference : Moved(index, [reference], node.Aux)[0];
        var kept = NewValue(LifetimeClass.Temporary, Word);
        Add(index, new Draft { Effect = MeaningEffect.Read, Operands = [at], Result = kept });

        var same = NewValue(LifetimeClass.Temporary, Word);
        Add(index, new Draft
        {
            Effect = MeaningEffect.Distinguish,
            Operands = [kept, Keyed(node.Constant.AsI64())],
            Result = same
        });

        return [new Edge(0, true, same, true), new Edge(0, true, nothing, true)];
    }

    private void Conditionally(int index, LiftedStretch stretch, ENode node, Dictionary<ENode, MeaningValue> values)
    {
        var operands = Operands(stretch, node, values, out _);
        if (operands.Count == 0)
            throw new MeaningLiftRefusal("A conditional raise reached the lift with no condition.");

        if (!Enum.IsDefined((SynthesizedFault)node.Aux))
            throw new MeaningLiftRefusal(
                $"A conditional raise gives the fault {node.Aux} but the engine raises no such fault.");

        Add(index, new Draft
        {
            Effect = MeaningEffect.Raise,
            Operands = [Named(NamedFaults.Raised((SynthesizedFault)node.Aux, _faults))],
            CanFault = true,
            Handler = stretch.Accepted,
            Edges = [new Edge(0, true, operands[0], false)]
        });
    }

    private void WritePreserved(int index, LiftedStretch stretch)
    {
        foreach (var (read, reaching) in stretch.Preserved)
        {
            if (!_shared.TryGetValue(read, out var home))
                continue;

            var source = Reaching(stretch, reaching, home.Type);
            if (source == home)
                continue;

            Add(index, new Draft { Effect = MeaningEffect.Write, Operands = [source], Result = home });
        }
    }

    // A fault can occur before the run writes a value into its home if that run is the region's first one. A parameter
    // is read from where the activation received it.
    private MeaningValue Reaching(LiftedStretch stretch, SsaValue? reaching, MeaningType type)
    {
        if (reaching is null) return Nothing(type);
        if (_arriving.TryGetValue(reaching, out var position)) return Receives(position, type);
        if (ComputedIn(stretch, reaching))
            throw new MeaningLiftRefusal(
                "A region keeps a value for its receiver that the region's own first run computes. A fault before it "
                + "would reach the receiver with the value unwritten.");

        return _shared.TryGetValue(reaching, out var held)
            ? held
            : throw new MeaningLiftRefusal(
                "A region keeps a location for its receiver and no run of the method holds the value reaching it.");
    }

    private static bool ComputedIn(LiftedStretch stretch, SsaValue value)
    {
        return stretch.Leaves.TryGetValue(value, out var defined)
               && stretch.Schedule.Contains(NodeOf(stretch, defined));
    }

    private void Copied(int index, LiftedStretch stretch)
    {
        if (stretch.Copies.Count == 0)
            return;

        List<(MeaningValue Dst, MeaningValue Src)> copies = [];
        HashSet<(MeaningValue, Value)> constants = [];
        foreach (var copy in stretch.Copies)
        {
            if (!_shared.TryGetValue(copy.Dst, out var merged))
                continue;

            // Merges of equal constants share one location and one of them writes it.
            if (copy.Constant is { } constant && !constants.Add((merged, constant))) continue;

            if (!_shared.TryGetValue(copy.Src, out var source))
            {
                // A struct local lives in memory and a merge of its versions moves nothing.
                if (_structs.Contains(copy.Src.Variable)) continue;

                throw new MeaningLiftRefusal(
                    "A merge takes a value no run of the method defines or receives.");
            }

            // Versions of a slot kept in one home are one location.
            if (source != merged) copies.Add((merged, source));
        }

        ParallelCopies.Emit(copies, new EdgeCopySink(this, index));
    }

    private void Close(int index, LiftedStretch stretch, Dictionary<ENode, MeaningValue> values)
    {
        switch (stretch.Exit)
        {
            case LiftedExit.Completes returned:
                Add(index, new Draft
                {
                    Effect = MeaningEffect.Return,
                    Operands = returned.Value is { } result ? [Read(stretch, result, values)] : []
                });

                return;
            case LiftedExit.Raises { Named: null, Thrown: { } held }:
                Add(index, new Draft
                {
                    Effect = MeaningEffect.Raise,
                    Operands = [Read(stretch, held, values)],
                    LocationArguments = [true],
                    CanFault = true,
                    Handler = stretch.Accepted
                });

                return;
            case LiftedExit.Raises { Named: { } named } raises:
                Add(index, new Draft
                {
                    Effect = MeaningEffect.Raise,
                    Operands = raises.Thrown is { } thrown
                        ? [Named(named), Read(stretch, thrown, values)]
                        : [Named(named)],
                    CanFault = true,
                    Handler = stretch.Accepted
                });

                return;
            case LiftedExit.Goes goes:
                Redirect(index, [new Edge(goes.Stretch, false, null, false)]);

                return;
            case LiftedExit.Branches branches:
                var taken = Compared(index, stretch, branches.Condition, values, MeaningRelation.NotEqual, null);
                Redirect(index,
                [
                    new Edge(branches.WhenSet, false, taken, true),
                    new Edge(branches.WhenClear, false, null, false)
                ]);

                return;
            case LiftedExit.Chooses chooses:
                Choose(index, stretch, chooses, values);

                return;
            case LiftedExit.Leaves leaves:
                Leave(index, leaves);

                return;
            default:
                throw new MeaningLiftRefusal($"The exit {stretch.Exit.GetType().Name} says where nothing goes.");
        }
    }

    private void Leave(int index, LiftedExit.Leaves leaves)
    {
        var resumed = Resumed(leaves.Region);
        var unwound = NewValue(LifetimeClass.Activation, MeaningType.Flag);
        Add(index, new Draft
        {
            Effect = MeaningEffect.Compare,
            Operands = [resumed, Counted(UnwoundToken)],
            Result = unwound,
            Relation = MeaningRelation.Equal
        });

        List<Edge> edges = [];
        for (var token = 0; token + 1 < leaves.Returns.Count; token++)
        {
            var matched = NewValue(LifetimeClass.Activation, MeaningType.Flag);
            Add(index, new Draft
            {
                Effect = MeaningEffect.Compare,
                Operands = [resumed, Counted(token)],
                Result = matched,
                Relation = MeaningRelation.Equal
            });

            edges.Add(new Edge(leaves.Returns[token], false, matched, true));
        }

        // A run that no edge enters runs only while a fault unwinds. It returns nowhere.
        if (leaves.Returns.Count > 0) edges.Add(new Edge(leaves.Returns[^1], false, null, false));

        Add(index, new Draft
        {
            Effect = MeaningEffect.Write, Operands = [Counted(UnwoundToken)], Result = resumed
        });
        Add(index, new Draft
        {
            Effect = MeaningEffect.Leave, Operands = [unwound, .. FaultParts(leaves.Region)], EnclosingRegion = leaves.Region
        });
        Redirect(index, edges);
    }

    private void Choose(
        int index, LiftedStretch stretch, LiftedExit.Chooses chooses, Dictionary<ENode, MeaningValue> values)
    {
        if (chooses.Cases.Count == 0)
            throw new MeaningLiftRefusal("A multi way exit with no case takes one destination and is not one.");

        List<Edge> edges = [];
        for (var position = 0; position < chooses.Cases.Count; position++)
        {
            var matched = Compared(
                index, stretch, chooses.Index, values, MeaningRelation.Equal, Counted(position));
            edges.Add(new Edge(chooses.Cases[position], false, matched, true));
        }

        edges.Add(new Edge(chooses.Otherwise, false, null, false));
        Redirect(index, edges);
    }

    private MeaningValue Compared(
        int index,
        LiftedStretch stretch,
        ExitValue value,
        Dictionary<ENode, MeaningValue> values,
        MeaningRelation relation,
        MeaningValue? against)
    {
        var read = Read(stretch, value, values);
        var returned = NewValue(LifetimeClass.Activation, MeaningType.Flag);
        Add(index, new Draft
        {
            Effect = MeaningEffect.Compare,
            Operands = [read, against ?? Nothing(read.Type)],
            Result = returned,
            Relation = relation
        });

        return returned;
    }

    private void Redirect(int index, IReadOnlyList<Edge> edges)
    {
        if (_drafts.Count == _start[index])
            return;

        var last = _drafts[^1];

        if (last.Effect is MeaningEffect.Return or MeaningEffect.Raise)
            return;

        last.Edges = edges;
    }

    private IReadOnlyList<MeaningValue> Operands(
        LiftedStretch stretch, ENode node, Dictionary<ENode, MeaningValue> values, out int? callee)
    {
        callee = node.Op is ENodeOp.Call ? node.Aux : null;
        List<MeaningValue> operands = [];
        var valued = Valued(node);
        for (var child = 0; child < valued; child++)
        {
            var read = NodeOf(stretch, node.Children[child]);
            var meaning = MeaningOperators.Of(read.Op);
            switch (meaning.Shape)
            {
                case OperatorShape.Orders:
                    continue;
                case OperatorShape.Names:
                    // A method named in the last operand of an indirect call is its callee. One named in any other
                    // operand is an address the call passes on.
                    if (node.Op is ENodeOp.CallVirt && child == valued - 1)
                    {
                        callee = read.Aux;

                        continue;
                    }

                    operands.Add(values.TryGetValue(read, out var naming) ? naming : Naming(read.Aux));

                    continue;
                case OperatorShape.Addresses:
                    operands.Add(values.TryGetValue(read, out var pointed) ? pointed : Pointing(read));

                    continue;
                case OperatorShape.Refused:
                    throw new MeaningLiftRefusal(
                        $"An operand came out of the operator {read.Op} that has no meaning this engine states.");
                // A constant is read as itself even where its node also leaves the run in a shared value. A host
                // call that makes an array reads the element type only from a constant operand.
                case OperatorShape.Constant:
                    operands.Add(Constant(read));

                    continue;
                default:
                    if (!values.TryGetValue(read, out var held))
                        throw new MeaningLiftRefusal(
                            $"The operand current for {read.Op} was read before anything defined it.");

                    operands.Add(held);

                    continue;
            }
        }

        return operands;
    }

    private MeaningValue Read(LiftedStretch stretch, ExitValue value, Dictionary<ENode, MeaningValue> values)
    {
        return value switch
        {
            ExitValue.Local held => Read(stretch, held.Class, values),
            ExitValue.Arriving arriving => _shared.TryGetValue(arriving.Value, out var shared)
                ? shared
                : throw new MeaningLiftRefusal(
                    "A terminator reads a value no run of the method defines or receives."),
            _ => throw new MeaningLiftRefusal(
                $"An exit gives a {value.GetType().Name} as its value but that has no value.")
        };
    }

    private static MeaningValue Read(LiftedStretch stretch, EClassId eclass, Dictionary<ENode, MeaningValue> values)
    {
        var node = NodeOf(stretch, eclass);

        return values.TryGetValue(node, out var held)
            ? held
            : throw new MeaningLiftRefusal($"The value current for {node.Op} was not written by the run.");
    }

    private MeaningValue Constant(ENode node)
    {
        if (_constants.TryGetValue(node, out var held)) return held;

        var bits = node.Constant.RawBits();
        held = node.Constant.Tag is ValueTag.Ref && bits != 0
            ? MeaningValue.Pooling(_next++, TypeOf(node), bits)
            : new MeaningValue(_next++, TypeOf(node), bits);
        _constants[node] = held;

        return held;
    }

    private MeaningValue Nothing(MeaningType type)
    {
        return new MeaningValue(_next++, type.IsReference ? MeaningType.Reference : type, 0);
    }

    private MeaningValue Counted(int position)
    {
        return new MeaningValue(_next++, Word, position);
    }

    private MeaningValue Displaced(int offset)
    {
        return new MeaningValue(_next++, Word, offset);
    }

    private MeaningValue Keyed(long key)
    {
        return new MeaningValue(_next++, Word, key);
    }

    private MeaningValue Named(int name)
    {
        return new MeaningValue(_next++, Word, name);
    }

    private MeaningValue Naming(int program)
    {
        return MeaningValue.Naming(_next++, Word, program);
    }

    private static int Names(IReadOnlyList<MeaningValue> operands)
    {
        if (operands.Count > 0) return operands.Count - 1;

        throw new MeaningLiftRefusal(
            "An invocation must give the program it enters or compute a value that gives it but this one has no values "
            + "at all.");
    }

    private MeaningValue Receives(int position, MeaningType type)
    {
        if (_received.TryGetValue(position, out var held))
            return held;

        held = NewValue(LifetimeClass.Activation, type);
        _received[position] = held;

        return held;
    }

    private string HostCallName(ENode node)
    {
        return HostCalls.NameOf(node.Aux)
               ?? throw new MeaningLiftRefusal("A host call reached the lift without a name.");
    }

    private MeaningValue NewValue(LifetimeClass lifetime, MeaningType type)
    {
        return new MeaningValue(_next++, lifetime, type);
    }

    private void Add(int index, Draft draft)
    {
        draft.Stretch = index;

        // An entry or leave belongs to the region waiting for a run. That may differ from the innermost region around
        // the run containing it.
        draft.EnclosingRegion ??= _region;
        draft.Filtering = _filtering;
        _drafts.Add(draft);
        if (draft.Result is { } result)
            _written.Add(result);
    }

    private IReadOnlyList<MeaningValue> Received(int count)
    {
        for (var position = 0; position < count; position++) Receives(position, Word);

        List<MeaningValue> received = [];
        foreach (var position in _received.Keys.Order())
            received.Add(_received[position]);

        foreach (var value in _shared.Values)
            if (!_written.Contains(value) && !received.Contains(value))
                received.Add(value);

        return received;
    }

    private MeaningValue? FindSingleResult()
    {
        MeaningValue? returned = null;
        foreach (var draft in _drafts)
        {
            if (draft.Effect is not MeaningEffect.Return || draft.Operands.Count == 0 || draft.Filtering)
                continue;

            if (returned is not null && returned != draft.Operands[0])
                return null;

            returned = draft.Operands[0];
        }

        return returned;
    }

    private IReadOnlyList<MeaningOp> Decoded(LiftedMethod method)
    {
        List<MeaningOp> operations = [];
        for (var position = 0; position < _drafts.Count; position++)
        {
            var draft = _drafts[position];
            List<(int Target, MeaningValue? Condition, bool WhenSet)> successors = [];
            foreach (var edge in draft.Edges)
                successors.Add((
                    edge.Following ? Following(method, draft.Stretch, position) : First(method, edge.Stretch, []),
                    edge.Condition, edge.WhenSet));

            operations.Add(new MeaningOp
            {
                Effect = draft.Effect,
                Operands = draft.Operands,
                Result = draft.Result,
                Callee = draft.Callee,
                EnteredBy = draft.EnteredBy,
                Relation = draft.Relation,
                ConvertsTo = draft.ConvertsTo,
                ReadsSigned = draft.ReadsSigned,
                HostCall = draft.HostCall,
                HostObjectArguments = draft.HostObjectArguments,
                ReturnsHostValue = draft.ReturnsHostObject,
                LocatableArguments = draft.LocationArguments,
                LocatableResult = draft.ResultNamesLocation,
                CanFault = draft.CanFault,
                Handler = draft.Handler is { } handler ? First(method, handler, []) : null,
                EnclosingRegion = draft.EnclosingRegion,
                Filtering = draft.Filtering,
                Resumption = draft.Resumption,
                Enters = draft.Enters,
                Control = successors.Count == 0 ? MeaningControl.None : new MeaningControl(successors)
            });
        }

        return ReturningCalls.After(operations, () => _next++);
    }

    private IReadOnlyList<MeaningRegion> BuildRegions(LiftedMethod method)
    {
        List<MeaningRegion> laid = [];
        foreach (var region in method.Regions)
            laid.Add(new MeaningRegion
            {
                Receiver = First(method, region.Receiver, []),
                Enclosing = region.Enclosing,
                Pending = region.Pending is { } owed ? First(method, owed, []) : null,
                Filter = region.Filter is { } filter ? First(method, filter, []) : null
            });

        return laid;
    }

    private int Following(LiftedMethod method, int stretch, int position)
    {
        if (position + 1 < _start[stretch] + _values[stretch])
            return position + 1;

        return method.Stretches[stretch].Exit is LiftedExit.Goes goes
            ? First(method, goes.Stretch, [])
            : throw new MeaningLiftRefusal(
                "A conditional raise ends a run with no successor. Skipping it reaches no operation.");
    }

    private int First(LiftedMethod method, int stretch, HashSet<int> walked)
    {
        if (!walked.Add(stretch))
            throw new MeaningLiftRefusal("A run with no operation reaches itself and control never advances.");

        if (_values[stretch] > 0)
            return _start[stretch];

        return method.Stretches[stretch].Exit is LiftedExit.Goes goes
            ? First(method, goes.Stretch, walked)
            : throw new MeaningLiftRefusal("A run has no operation and no destination.");
    }

    // A program begins at its first operation. If the entry run is empty, the operations of the run it reaches move to
    // the front.
    private void MoveEntryFirst(LiftedMethod method)
    {
        var entry = First(method, 0, []);
        if (entry == 0) return;

        var opens = 0;
        while (_start[opens] != entry || _values[opens] == 0) opens++;

        var moved = _drafts.GetRange(entry, _values[opens]);
        _drafts.RemoveRange(entry, moved.Count);
        _drafts.InsertRange(0, moved);

        for (var stretch = 0; stretch < opens; stretch++)
            _start[stretch] += moved.Count;

        _start[opens] = 0;
    }

    private sealed class EdgeCopySink : ICopySink<MeaningValue>
    {
        private readonly MeaningAssembler _owner;
        private readonly int _index;
        private readonly Dictionary<int, MeaningValue> _saved = [];

        public EdgeCopySink(MeaningAssembler owner, int index)
        {
            _owner = owner;
            _index = index;
        }

        public void Copy(MeaningValue dst, MeaningValue src)
        {
            _owner.Add(_index, new Draft { Effect = MeaningEffect.Write, Operands = [src], Result = dst });
        }

        public MeaningValue Temp(int slot, MeaningValue like)
        {
            if (_saved.TryGetValue(slot, out var held))
                return held;

            held = _owner.NewValue(LifetimeClass.Temporary, like.Type);
            _saved[slot] = held;

            return held;
        }

        public Exception Refusal(string message)
        {
            return new MeaningLiftRefusal(message);
        }
    }

    private sealed class Draft
    {
        public required MeaningEffect Effect { get; init; }
        public IReadOnlyList<MeaningValue> Operands { get; init; } = [];
        public MeaningValue? Result { get; init; }
        public int? Callee { get; init; }
        public int? EnteredBy { get; init; }
        public MeaningRelation? Relation { get; init; }
        public MeaningType? ConvertsTo { get; init; }
        public bool ReadsSigned { get; init; }
        public string? HostCall { get; init; }
        public IReadOnlyList<bool>? HostObjectArguments { get; init; }
        public bool? ReturnsHostObject { get; init; }
        public IReadOnlyList<bool>? LocationArguments { get; init; }
        public bool ResultNamesLocation { get; init; }
        public bool CanFault { get; init; }
        public int? Handler { get; init; }
        public int? Resumption { get; init; }
        public int? Enters { get; init; }
        public int? EnclosingRegion { get; set; }
        public bool Filtering { get; set; }
        public IReadOnlyList<Edge> Edges { get; set; } = [];
        public int Stretch { get; set; }
    }

    private readonly record struct Edge(int Stretch, bool Following, MeaningValue? Condition, bool WhenSet);
}
