using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class SsaSolver<TFact>
{
    private readonly ISsaAnalysis<TFact> _analysis;
    private readonly SsaContext _ssa;

    public SsaSolver(SsaContext ssa, ISsaAnalysis<TFact> analysis)
    {
        _ssa = ssa;
        _analysis = analysis;
    }

    public SsaFacts<TFact> Solve()
    {
        var edges = _analysis as ISsaEdgeAnalysis<TFact>;
        var reach = edges is null ? null : new SsaExecutable();
        var facts = new SsaFacts<TFact>(_analysis, reach);

        Dictionary<SsaValue, List<ISsaTransfer<TFact>>> readers = [];
        foreach (var transfer in _analysis.Transfers)
        foreach (var value in transfer.Reads)
        {
            if (!readers.TryGetValue(value, out var list))
                readers[value] = list = [];
            list.Add(transfer);
        }

        Dictionary<Block, List<ISsaTransfer<TFact>>> inBlock = [];
        if (edges is not null)
            foreach (var transfer in _analysis.Transfers)
            {
                var block = edges.BlockOf(transfer);
                if (!inBlock.TryGetValue(block, out var list))
                    inBlock[block] = list = [];
                list.Add(transfer);
            }

        Queue<ISsaTransfer<TFact>> transfers = new(edges is null ? _analysis.Transfers : []);
        HashSet<ISsaTransfer<TFact>> transfersQueued = new(transfers);
        Queue<SsaPhi> phis = new(edges is null ? _ssa.Phis : []);
        HashSet<SsaPhi> phisQueued = [..phis];

        if (edges is not null && reach is not null)
            foreach (var entry in edges.Entries)
                if (reach.AddBlock(entry))
                    EnqueueBlock(entry, inBlock, transfers, transfersQueued);

        while (phis.Count > 0 || transfers.Count > 0)
        {
            if (phis.TryDequeue(out var phi))
            {
                phisQueued.Remove(phi);
                Merge(phi, facts);
            }
            else
            {
                var transfer = transfers.Dequeue();
                transfersQueued.Remove(transfer);
                transfer.Run(facts);

                if (edges is not null && reach is not null)
                    Follow(edges.BlockOf(transfer), edges, reach, facts, inBlock, transfers, transfersQueued, phis,
                        phisQueued);
            }

            foreach (var changed in facts.TakeChanged())
            {
                if (readers.TryGetValue(changed, out var reading))
                    foreach (var next in reading)
                        if ((edges is null || reach!.IsExecutable(edges.BlockOf(next))) && transfersQueued.Add(next))
                            transfers.Enqueue(next);

                foreach (var next in _ssa.PhisReading(changed))
                    if (phisQueued.Add(next))
                        phis.Enqueue(next);
            }
        }

        return facts;
    }

    private static void EnqueueBlock(
        Block block,
        Dictionary<Block, List<ISsaTransfer<TFact>>> inBlock,
        Queue<ISsaTransfer<TFact>> transfers,
        HashSet<ISsaTransfer<TFact>> transfersQueued)
    {
        if (!inBlock.TryGetValue(block, out var list)) return;

        foreach (var next in list)
            if (transfersQueued.Add(next))
                transfers.Enqueue(next);
    }

    private void Follow(
        Block block,
        ISsaEdgeAnalysis<TFact> edges,
        SsaExecutable reach,
        SsaFacts<TFact> facts,
        Dictionary<Block, List<ISsaTransfer<TFact>>> inBlock,
        Queue<ISsaTransfer<TFact>> transfers,
        HashSet<ISsaTransfer<TFact>> transfersQueued,
        Queue<SsaPhi> phis,
        HashSet<SsaPhi> phisQueued)
    {
        foreach (var successor in edges.Successors(block, facts))
        {
            if (!reach.AddEdge(block, successor)) continue;

            foreach (var phi in _ssa.PhisAt(successor))
                if (phisQueued.Add(phi))
                    phis.Enqueue(phi);

            if (reach.AddBlock(successor))
                EnqueueBlock(successor, inBlock, transfers, transfersQueued);
        }
    }

    private void Merge(SsaPhi phi, SsaFacts<TFact> facts)
    {
        var met = _analysis.Top;
        var counted = false;

        foreach (var (pred, incoming) in phi.Sources)
        {
            if (facts.Executable is { } reach && !reach.IsExecutable(pred, phi.Header)) continue;
            if (!_analysis.CountsSource(phi, pred)) continue;

            var fact = facts.Of(incoming);
            met = counted ? _analysis.Meet(met, fact) : fact;
            counted = true;
        }

        facts.Set(phi.Result, _analysis.AtPhi(phi, counted ? met : _analysis.Top));
    }
}
