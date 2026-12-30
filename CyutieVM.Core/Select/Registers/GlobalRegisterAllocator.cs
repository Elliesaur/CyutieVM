using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Select.Phi;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Registers;

/// <summary>Computes liveness and interference over a whole method in SSA form.</summary>
internal static class GlobalRegisterAllocator
{
    public static GlobalRegisterAllocation Allocate(
        EchoCfg cfg,
        SsaContext ssa,
        IReadOnlyList<Block> blockOrder,
        int mostHomed,
        RegisterLayout layout,
        CallConvention? convention = null,
        IReadOnlyList<int>? flatArgumentLayout = null,
        int? argumentSlots = null,
        bool written = true)
    {
        var events = BuildEvents(cfg, ssa);
        var headerDefs = BuildHeaderDefs(cfg, ssa);

        var phiUses = BuildPhiUses(ssa);

        var (liveIn, liveOut) =
            ComputeLiveness(cfg, ssa, blockOrder, events, phiUses);

        // A read is added at each region entry. A handler then finds the value even if a fault comes before the region
        // writes it.
        if (StoredIntoRegions(cfg, ssa, liveIn) is { Count: > 0 } carried)
        {
            foreach (var (entry, values) in carried)
                events[entry].InsertRange(0, values.Select(value => new DefUseEvent(false, value)));

            (liveIn, liveOut) = ComputeLiveness(cfg, ssa, blockOrder, events, phiUses);
        }

        var interference =
            BuildInterference(cfg, events, headerDefs, liveOut);

        var relevant = new HashSet<SsaValue>();
        foreach (var s in liveIn.Values) relevant.UnionWith(s);
        foreach (var s in liveOut.Values) relevant.UnionWith(s);
        foreach (var v in ssa.Definitions)
            // ssa.Uses still lists reads in blocks that SCCP has pruned and only IsDead rules them out.
            if (ssa.Uses(v).Count > 0 && !ssa.IsDead(v))
                relevant.Add(v);

        var (file, pinned) = FileFor(relevant, convention, flatArgumentLayout, argumentSlots, layout);

        // Pinned parameters come first to place their fixed registers before anything competes for them.
        IReadOnlyList<SsaValue> order = [.. relevant.OrderByDescending(pinned.ContainsKey).ThenBy(v => v.Id)];
        var clashes = interference.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<SsaValue>)kv.Value);
        var placed = RegisterFileAndCellsProvider.PlaceByInterference(order, clashes, pinned, file);

        // Blocks also pass outgoing values through these temps with locations chosen later. The count allows for the
        // worst case of one temp per two copies.
        var phiCopyTemps = Math.Max(ComputePhiCopyTemps(cfg, ssa, placed.Registers, placed.Cells), mostHomed / 2);

        var budget = written ? convention?.SpillSlotCount ?? int.MaxValue : int.MaxValue;
        if (placed.CellsUsed + phiCopyTemps > budget)
            // A whole program compile keeps such a method as CLR code and a standalone compile throws.
            throw new UnsupportedIlException(null,
                $"Method needs {placed.CellsUsed} spill slots plus {phiCopyTemps} phi-copy temp slots and exceeds the "
                + $"{budget}-cell frame spill band. This compiler targets bounded methods.");

        return new GlobalRegisterAllocation(
            placed.Registers,
            placed.Cells,
            phiCopyTemps,
            placed.CellsUsed,
            liveIn.ToDictionary(kv => kv.Key, kv => kv.Value),
            liveOut.ToDictionary(kv => kv.Key, kv => kv.Value),
            flatArgumentLayout,
            clashes);
    }

    private static Dictionary<Block, List<DefUseEvent>> BuildEvents(EchoCfg cfg, SsaContext ssa)
    {
        var events = new Dictionary<Block, List<DefUseEvent>>();
        foreach (var block in cfg.Blocks)
        {
            var list = new List<DefUseEvent>();
            foreach (var ins in block.OrderedInstructions())
            {
                if (ssa.ReachingDefinitions.TryGetValue(ins, out var used))
                {
                    list.Add(new DefUseEvent(false, used));
                }
                else if (ssa.DefinedBy.TryGetValue(ins, out var defined))
                {
                    // A select reads the two values from its arms although no instruction refers to them.
                    if (ssa.ConvertedDiamondAt(block)?.SelectedBy(ins) is { } selected)
                        foreach (var read in new[] { selected.WhenTaken, selected.WhenFallingThrough })
                            if (!ReferenceEquals(read.DefBlock, block))
                                list.Add(new DefUseEvent(false, read));

                    list.Add(new DefUseEvent(true, defined));
                }
            }

            events[block] = list;
        }

        return events;
    }

    private static Dictionary<Block, List<SsaValue>> BuildHeaderDefs(EchoCfg cfg, SsaContext ssa)
    {
        var result = new Dictionary<Block, List<SsaValue>>();
        foreach (var block in cfg.Blocks)
            result[block] = [];
        foreach (var v in ssa.Definitions)
            // A pass may have pruned the block that defines a value.
            if ((v.IsPhi || v.IsEntry) && result.ContainsKey(v.DefBlock))
                result[v.DefBlock].Add(v);
        return result;
    }

    private static Dictionary<Block, List<SsaValue>> StoredIntoRegions(
        EchoCfg cfg, SsaContext ssa, Dictionary<Block, IReadOnlySet<SsaValue>> liveIn)
    {
        Dictionary<Block, List<SsaValue>> carried = [];
        foreach (var region in cfg.ExceptionHandlers)
        {
            var guarded = new HashSet<Block>(region.ProtectedBlocks);
            var entry = region.ProtectedBlocks.FirstOrDefault(candidate =>
                region.ProtectedBlocks.All(block => cfg.Dominators.Dominates(candidate, block)));
            if (entry is null || !liveIn.ContainsKey(entry))
                continue;

            foreach (var handler in region.Handlers)
            {
                IEnumerable<Block> starts = handler.FilterBlocks is { Count: > 0 } filter
                    ? [handler.HandlerEntry, filter[0]]
                    : [handler.HandlerEntry];

                foreach (var start in starts)
                {
                    if (!liveIn.TryGetValue(start, out var read))
                        continue;

                    foreach (var value in read.Where(value => guarded.Contains(value.DefBlock)).OrderBy(value => value.Id))
                    {
                        if (ssa.Entering(entry, value.Variable, cfg.Dominators) is not { } reaching
                            || guarded.Contains(reaching.DefBlock)
                            || ssa.IsDead(reaching)
                            || reaching is { IsEntry: true, Variable.IsParameter: false })
                            continue;

                        var held = carried.TryGetValue(entry, out var list) ? list : carried[entry] = [];
                        if (!held.Contains(reaching))
                            held.Add(reaching);
                    }
                }
            }
        }

        return carried;
    }

    private static Dictionary<Block, HashSet<SsaValue>> BuildPhiUses(SsaContext ssa)
    {
        var result = new Dictionary<Block, HashSet<SsaValue>>();
        foreach (var phi in ssa.Phis)
        {
            // BlockLowerer.ComputeOutputs never computes the sources of a dead phi. Keeping them live here would copy a
            // value that does not exist.
            if (ssa.IsDead(phi.Result))
                continue;
            foreach (var (pred, incoming) in phi.Sources)
                (result.TryGetValue(pred, out var s) ? s : result[pred] = []).Add(incoming);
        }

        return result;
    }

    private static (Dictionary<Block, IReadOnlySet<SsaValue>> LiveIn, Dictionary<Block, IReadOnlySet<SsaValue>> LiveOut)
        ComputeLiveness(
            EchoCfg cfg,
            SsaContext ssa,
            IReadOnlyList<Block> blockOrder,
            Dictionary<Block, List<DefUseEvent>> events,
            Dictionary<Block, HashSet<SsaValue>> phiUses)
    {
        var phiDefs = new Dictionary<Block, HashSet<SsaValue>>();
        var allDefs = new Dictionary<Block, HashSet<SsaValue>>();
        var upExposed = new Dictionary<Block, HashSet<SsaValue>>();
        foreach (var block in cfg.Blocks)
        {
            phiDefs[block] = [];
            allDefs[block] = [];
            upExposed[block] = [];
        }

        foreach (var v in ssa.Definitions)
        {
            if (!allDefs.TryGetValue(v.DefBlock, out var defsHere))
                continue;
            defsHere.Add(v);
            // A dead phi in phiDefs would become live in and get a home.
            if (v.IsPhi && !ssa.IsDead(v)) phiDefs[v.DefBlock].Add(v);
        }

        foreach (var block in cfg.Blocks)
        foreach (var e in events[block])
            if (!e.IsDef && !ReferenceEquals(e.Value.DefBlock, block))
                upExposed[block].Add(e.Value);

        // A fault jumps to a handler without a CFG edge. Values the handler reads have to stay live out of every
        // protected block.
        var faulting = cfg.HandlerEdges.ToLookup(edge => edge.From, edge => edge.To);

        var liveIn = new Dictionary<Block, HashSet<SsaValue>>();
        var liveOut = new Dictionary<Block, HashSet<SsaValue>>();
        foreach (var block in cfg.Blocks)
        {
            liveIn[block] = [];
            liveOut[block] = [];
        }

        IReadOnlyList<Block> sweep = [.. blockOrder.Reverse()];
        var changed = true;

        var newOut = new HashSet<SsaValue>();
        var newIn = new HashSet<SsaValue>();
        while (changed)
        {
            changed = false;
            foreach (var block in sweep)
            {
                newOut.Clear();
                foreach (var succ in block.Successors)
                foreach (var v in liveIn[succ])
                    if (!phiDefs[succ].Contains(v))
                        newOut.Add(v);
                if (phiUses.TryGetValue(block, out var fed))
                    newOut.UnionWith(fed);

                // Everything live into a handler of this block is live out of this block except the phis that the
                // handler defines.
                foreach (var receiver in faulting[block])
                foreach (var v in liveIn[receiver])
                    if (!phiDefs[receiver].Contains(v))
                        newOut.Add(v);

                newIn.Clear();
                newIn.UnionWith(phiDefs[block]);
                newIn.UnionWith(upExposed[block]);
                foreach (var v in newOut)
                    if (!allDefs[block].Contains(v))
                        newIn.Add(v);

                if (!newOut.SetEquals(liveOut[block]))
                {
                    liveOut[block] = [.. newOut];
                    changed = true;
                }

                if (!newIn.SetEquals(liveIn[block]))
                {
                    liveIn[block] = [.. newIn];
                    changed = true;
                }
            }
        }

        return (
            liveIn.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<SsaValue>)kv.Value),
            liveOut.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<SsaValue>)kv.Value));
    }

    private static Dictionary<SsaValue, HashSet<SsaValue>> BuildInterference(
        EchoCfg cfg,
        Dictionary<Block, List<DefUseEvent>> events,
        Dictionary<Block, List<SsaValue>> headerDefs,
        Dictionary<Block, IReadOnlySet<SsaValue>> liveOut)
    {
        var adj = new Dictionary<SsaValue, HashSet<SsaValue>>();

        void Interfere(SsaValue a, SsaValue b)
        {
            if (ReferenceEquals(a, b)) return;
            (adj.TryGetValue(a, out var sa) ? sa : adj[a] = []).Add(b);
            (adj.TryGetValue(b, out var sb) ? sb : adj[b] = []).Add(a);
        }

        void DefineAgainst(SsaValue def, HashSet<SsaValue> live)
        {
            foreach (var w in live)
                Interfere(def, w);
        }

        foreach (var block in cfg.Blocks)
        {
            var live = new HashSet<SsaValue>(liveOut[block]);
            var stream = events[block];
            for (var i = stream.Count - 1; i >= 0; i--)
            {
                var e = stream[i];
                if (e.IsDef)
                {
                    DefineAgainst(e.Value, live);
                    live.Remove(e.Value);
                }
                else
                {
                    live.Add(e.Value);
                }
            }

            // Header definitions happen in parallel and must all interfere with each other.
            foreach (var hd in headerDefs[block])
                live.Add(hd);
            foreach (var hd in headerDefs[block])
                DefineAgainst(hd, live);
        }

        return adj;
    }

    private static int ComputePhiCopyTemps(
        EchoCfg cfg,
        SsaContext ssa,
        IReadOnlyDictionary<SsaValue, byte> registers,
        IReadOnlyDictionary<SsaValue, int> spillSlots)
    {
        CopyLocation? LocationOf(SsaValue value)
        {
            if (registers.TryGetValue(value, out var reg)) return new CopyLocation(true, reg);
            if (spillSlots.TryGetValue(value, out var slot)) return new CopyLocation(false, slot);
            return null;
        }

        var maxTemps = 0;
        foreach (var pred in cfg.Blocks)
        foreach (var succ in pred.Successors)
        {
            var phis = ssa.PhisAt(succ);
            if (phis.Count == 0)
                continue;

            var copies = new List<(CopyLocation Dst, CopyLocation Src)>(phis.Count);
            foreach (var phi in phis)
            {
                if (LocationOf(phi.Result) is not { } dst)
                    continue;
                if (LocationOf(phi.IncomingFrom(pred)) is { } src)
                    copies.Add((dst, src));
            }

            maxTemps = Math.Max(maxTemps, ParallelCopies.TempsNeeded(copies));
        }

        return maxTemps;
    }

    private static (RegisterFileInfo File, Dictionary<SsaValue, byte> Pinned) FileFor(
        HashSet<SsaValue> relevant,
        CallConvention? convention,
        IReadOnlyList<int>? flatArgumentLayout,
        int? argumentSlots,
        RegisterLayout layout)
    {
        var withheld = new HashSet<byte>(layout.Reserved);
        var pinned = new Dictionary<SsaValue, byte>();

        // Every argument slot a caller writes. The pool may reuse any slot missing from this set.
        var received = new HashSet<int>();
        if (flatArgumentLayout is not null)
            foreach (var start in flatArgumentLayout)
                received.Add(start);
        for (var slot = 0; slot < (argumentSlots ?? 0); slot++)
            received.Add(slot);

        if (convention is not null)
        {
            foreach (var (reg, _) in convention.CalleeSaved)
                withheld.Add(reg);

            foreach (var v in relevant)
            {
                if (!v.IsEntry || !v.Variable.IsParameter)
                    continue;
                var index = v.Variable.Index;
                // A struct parameter takes one slot per field and shifts the slots after it. The receiver has signature
                // index -1 and goes in slot 0.
                var slot = index < 0
                    ? 0
                    : flatArgumentLayout is not null && index < flatArgumentLayout.Count
                        ? flatArgumentLayout[index]
                        : index;
                if (slot >= convention.Arguments.Count)
                    throw new UnsupportedIlException(null,
                        $"Method parameter {index} maps to flat slot {slot} past the convention's "
                        + $"{convention.Arguments.Count} argument slots. The CFG backend falls back when a parameter "
                        + "would be mishandled.");
                var loc = convention.Arguments[slot];
                if (loc.Kind != LocationKind.Register)
                    continue;
                if (layout.IsReserved(loc.Register))
                    throw new NotSupportedException(
                        $"Convention for method {convention.MethodId} pins parameter {index} to reserved register "
                        + $"R{loc.Register} that this build never allocates. A convention draws its argument registers "
                        + "from the allocatable pool.");
                pinned[v] = loc.Register;
                withheld.Add(loc.Register);
            }

            // Pinning misses argument slots that placement never queries. Every slot in a register is withheld from the
            // pool.
            foreach (var slot in received)
                if (slot < convention.Arguments.Count
                    && convention.Arguments[slot] is { Kind: LocationKind.Register } argument)
                    withheld.Add(argument.Register);
        }

        return (new RegisterFileInfo { Allocatable = layout.Allocatable, Withheld = withheld }, pinned);
    }

    private readonly record struct DefUseEvent(bool IsDef, SsaValue Value);

    private readonly record struct CopyLocation(bool IsRegister, int Index);
}
