using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Generate.Lift;

internal sealed class PendingFinallys
{
    private static readonly PendingFinallys None = new([], null);

    private readonly Dictionary<Block, int> _ending;
    private readonly Dictionary<EhRegion, int> _byRegion = new(ReferenceEqualityComparer.Instance);
    private readonly EchoCfg? _cfg;

    private PendingFinallys(IReadOnlyList<PendingFinally> owed, EchoCfg? cfg)
    {
        Pending = owed;
        _cfg = cfg;
        _ending = new Dictionary<Block, int>(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < owed.Count; at++)
        foreach (var block in owed[at].Island)
            if (Ends(block))
                _ending[block] = at;

        for (var at = 0; at < owed.Count; at++)
            _byRegion[owed[at].Region] = at;
    }

    /// <summary>Gets the pending runs in handler table order.</summary>
    public IReadOnlyList<PendingFinally> Pending { get; }

    public static PendingFinallys Of(LoweredMethod lowered)
    {
        if (lowered.Cfg.ExceptionHandlers.Count == 0) return None;

        List<PendingFinally> owed = [];
        foreach (var region in lowered.Cfg.ExceptionHandlers)
        foreach (var handler in region.Handlers)
        {
            if (handler.Kind is not HandlerKind.Finally) continue;

            var island = new HashSet<Block>(handler.HandlerBlocks, ReferenceEqualityComparer.Instance);
            Islanded(island);
            owed.Add(new PendingFinally
            {
                Entry = handler.HandlerEntry,
                Island = island,
                Region = region,
                Enters = GuardedEntry.Of(lowered.Cfg, region.ProtectedBlocks)
            });
        }

        return owed.Count == 0 ? None : new PendingFinallys(owed, lowered.Cfg);
    }

    public int? Ending(Block block)
    {
        return _ending.TryGetValue(block, out var at) ? at : null;
    }

    /// <summary>Returns the runs an edge leaves from the innermost out.</summary>
    public IReadOnlyList<int> Leaving(Block from, Block to)
    {
        List<int> leaving = [];
        if (_cfg is null) return leaving;

        HashSet<EhRegion> staying = new(ReferenceEqualityComparer.Instance);
        for (var region = _cfg.Protecting(to); region is not null; region = region.Parent)
            staying.Add(region);

        for (var region = _cfg.Protecting(from); region is not null; region = region.Parent)
            if (!staying.Contains(region) && _byRegion.TryGetValue(region, out var at))
                leaving.Add(at);

        return leaving;
    }

    private static void Islanded(IReadOnlySet<Block> island)
    {
        var ends = false;
        foreach (var block in island)
        {
            foreach (var successor in block.Successors)
                if (!island.Contains(successor))
                    throw new MeaningLiftRefusal(
                        "A run an activation requires has an edge out of itself and can end away from where the "
                        + "entering path says.");

            foreach (var predecessor in block.Predecessors)
                if (!island.Contains(predecessor))
                    throw new MeaningLiftRefusal(
                        "A run an activation requires is entered by an edge of the method around it. Nothing "
                        + "identifies what entered it.");

            foreach (var instruction in BlockInstructions.Of(block))
                if (instruction.OpCode.Code is CilCode.Leave or CilCode.Leave_S)
                    throw new MeaningLiftRefusal(
                        "A run an activation requires leaves an extent of its own. The lift records only one value for "
                        + "where a run was entered from and cannot nest.");

            ends |= Ends(block);
        }

        if (!ends)
            throw new MeaningLiftRefusal(
                "A run an activation requires has no endfinally and the walk cannot continue from it.");
    }

    private static bool Ends(Block block)
    {
        foreach (var instruction in BlockInstructions.Of(block))
            if (instruction.OpCode.Code is CilCode.Endfinally)
                return true;

        return false;
    }
}
