using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Runs the hashed-equality rewrite over one method's e-graph under a budget.</summary>
internal sealed class HashedEqualityPass
{
    private readonly int _budget;
    private readonly KeySchedule _keys;
    private int _nextOrdinal;
    private int _spent;

    public HashedEqualityPass(KeySchedule keys, int budget)
    {
        _keys = keys;
        _budget = budget;
    }

    public int Run(EGraph.EGraph graph, int methodProgramIndex,
        IReadOnlySet<EClassId>? aimedAt = null)
    {
        var remaining = _budget - _spent;
        if (remaining <= 0) return 0;

        var rule = new HashedEqualityRule(_keys, methodProgramIndex, remaining, _nextOrdinal, aimedAt);

        var matches = rule.Search(graph).ToList();
        _nextOrdinal += rule.ConsumedOrdinals;
        _spent += matches.Count;
        foreach (var match in matches)
            rule.Apply(graph, match);

        graph.Rebuild();
        return matches.Count;
    }
}
