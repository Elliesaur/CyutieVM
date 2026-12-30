namespace CyutieVM.Core.Protection.Mba;

/// <summary>Runs the MBA expansion over one method's e-graph under a budget.</summary>
internal sealed class MbaHardeningPass : IGraphExpansion
{
    private readonly int _budget;
    private readonly KeySchedule _keys;
    private int _nextOrdinal;
    private int _spent;

    public MbaHardeningPass(KeySchedule keys, int budget)
    {
        _keys = keys;
        _budget = budget;
    }

    public int Run(EGraph.EGraph graph, int methodProgramIndex)
    {
        var remaining = _budget - _spent;
        if (remaining <= 0) return 0;

        var rule = new MbaExpandRule(new LinearMbaEngine(_keys.DiversificationSeed), _keys, methodProgramIndex,
            remaining, _nextOrdinal);

        var matches = rule.Search(graph).ToList();
        _nextOrdinal += rule.ConsumedOrdinals;
        _spent += matches.Count;
        foreach (var match in matches)
        {
            rule.Apply(graph, match);

            // Mark after the union to flag the class that both forms now share. Extraction then avoids the replaced
            // form.
            graph.MarkExpanded(match.Root);
        }

        graph.Rebuild();
        return matches.Count;
    }
}
