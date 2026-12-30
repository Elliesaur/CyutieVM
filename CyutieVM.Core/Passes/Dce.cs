using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes;

/// <summary>Removes dead code and dead blocks across the whole graph.</summary>
internal sealed class Dce : IPass
{
    public string Name => "Dce";

    public bool Run(EchoCfg cfg, SsaContext ssa)
    {
        var changed = cfg.PruneUnreachable();

        var liveBlocks = new HashSet<Block>(cfg.Blocks);

        // A merge left over from a removed block would ask for a value that nothing makes.
        var handlerEdges = cfg.HandlerEdges.ToHashSet();
        changed |= ssa.Prune(
            liveBlocks, (from, to) => from.Successors.Contains(to) || handlerEdges.Contains((from, to)));

        // SSA uses are frozen when SSA is built and still list instructions of blocks that PruneUnreachable dropped.
        var liveInstructions = new HashSet<CilInstruction>();
        foreach (var block in cfg.Blocks)
        foreach (var ins in block.OrderedInstructions())
            liveInstructions.Add(ins);

        bool HasLiveRealUse(SsaValue value)
        {
            return ssa.Uses(value).Any(liveInstructions.Contains);
        }

        // A live phi keeps its sources live even when they have no direct use.
        var phiByResult = new Dictionary<SsaValue, SsaPhi>();
        foreach (var phi in ssa.Phis)
            phiByResult[phi.Result] = phi;

        var live = new HashSet<SsaValue>();
        var worklist = new Queue<SsaValue>();

        void MarkLive(SsaValue value)
        {
            if (value.IsEntry) return;
            if (live.Add(value))
                worklist.Enqueue(value);
        }

        foreach (var value in ssa.Definitions)
        {
            if (value.IsEntry) continue;
            if (!liveBlocks.Contains(value.DefBlock))
                continue;
            if (HasLiveRealUse(value))
                MarkLive(value);
        }

        while (worklist.Count > 0)
        {
            var value = worklist.Dequeue();
            if (!value.IsPhi || !phiByResult.TryGetValue(value, out var phi))
                continue;

            foreach (var (pred, incoming) in phi.Sources)
                if (liveBlocks.Contains(pred))
                    MarkLive(incoming);
        }

        foreach (var value in ssa.Definitions)
        {
            if (value.IsEntry) continue;
            if (!liveBlocks.Contains(value.DefBlock)) continue;
            if (live.Contains(value)) continue;
            if (ssa.IsDead(value))
                continue;
            ssa.MarkDead(value);
            changed = true;
        }

        return changed;
    }
}
