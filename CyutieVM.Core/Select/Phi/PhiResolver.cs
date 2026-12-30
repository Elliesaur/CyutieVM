using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Phi;

internal static class PhiResolver
{
    public static IReadOnlyList<PhiCopy> EdgeCopies(Block pred, Block succ, SsaContext ssa)
    {
        var phis = ssa.PhisAt(succ);
        if (phis.Count == 0)
            return [];

        var copies = new List<PhiCopy>(phis.Count);
        foreach (var phi in phis)
        {
            copies.Add(new PhiCopy(
                phi.Result, phi.IncomingFrom(pred),
                ssa.TryGetConstant(phi.Result, out var constant) ? constant : null));
        }

        return copies;
    }

    /// <summary>Orders parallel copies into steps that read each source before it is overwritten.</summary>
    public static IReadOnlyList<ParallelCopyStep<TLoc>> SequenceParallelCopies<TLoc>(
        IReadOnlyList<(TLoc Dst, TLoc Src)> copies)
        where TLoc : notnull
    {
        var comparer = EqualityComparer<TLoc>.Default;

        var src = new Dictionary<TLoc, TLoc>(comparer);
        var isTemp = new Dictionary<TLoc, bool>(comparer);
        var tempOf = new Dictionary<TLoc, int>(comparer);
        var order = new List<TLoc>();

        foreach (var (dst, thisSrc) in copies)
        {
            if (comparer.Equals(dst, thisSrc))
                continue;
            if (!src.TryAdd(dst, thisSrc))
                throw new ArgumentException(
                    $"SequenceParallelCopies requires distinct destinations: '{dst}' is targeted by more than one "
                    + $"copy.",
                    nameof(copies));
            isTemp[dst] = false;
            order.Add(dst);
        }

        var remaining = new HashSet<TLoc>(order, comparer);
        var steps = new List<ParallelCopyStep<TLoc>>(order.Count);
        var nextTempSlot = 0;

        // True while another pending copy still reads the value of `loc`.
        bool IsNeededAsSrc(TLoc loc)
        {
            return remaining.Any(d => !isTemp[d] && comparer.Equals(src[d], loc));
        }

        while (remaining.Count > 0)
        {
            TLoc readyDst = default!;
            var foundReady = false;
            foreach (var d in order)
            {
                if (!remaining.Contains(d) || IsNeededAsSrc(d))
                    continue;
                readyDst = d;
                foundReady = true;
                break;
            }

            if (foundReady)
            {
                steps.Add(isTemp[readyDst]
                    ? ParallelCopyStep<TLoc>.MoveFromTemp(readyDst, tempOf[readyDst])
                    : ParallelCopyStep<TLoc>.Move(readyDst, src[readyDst]));
                remaining.Remove(readyDst);
                continue;
            }

            // The remaining destinations form a cycle.
            var cycleDst = order.First(remaining.Contains);
            var tempSlot = nextTempSlot++;
            steps.Add(ParallelCopyStep<TLoc>.MoveToTemp(tempSlot, cycleDst));

            foreach (var d in order)
                if (remaining.Contains(d) && !isTemp[d] && comparer.Equals(src[d], cycleDst))
                {
                    isTemp[d] = true;
                    tempOf[d] = tempSlot;
                }
        }

        return steps;
    }

    public static IReadOnlyList<(Block From, Block To)> CriticalEdges(EchoCfg cfg)
    {
        var result = new List<(Block From, Block To)>();
        foreach (var pred in cfg.Blocks)
        {
            if (pred.Successors.Count <= 1)
                continue;
            foreach (var succ in pred.Successors)
                if (succ.Predecessors.Count > 1)
                    result.Add((pred, succ));
        }

        return result;
    }
}
