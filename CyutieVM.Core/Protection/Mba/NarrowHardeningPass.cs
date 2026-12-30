namespace CyutieVM.Core.Protection.Mba;

/// <summary>Runs the narrowing identity over one method's graphs under a budget.</summary>
internal sealed class NarrowHardeningPass : IGraphExpansion
{
    private readonly int _budget;
    private int _spent;

    public NarrowHardeningPass(int budget)
    {
        _budget = budget;
    }

    public int Run(EGraph.EGraph graph, int methodProgramIndex)
    {
        var remaining = _budget - _spent;
        if (remaining <= 0) return 0;

        var rule = new NarrowIdentityRule(remaining);
        var matches = rule.Search(graph).ToList();
        _spent += matches.Count;
        foreach (var match in matches) rule.Apply(graph, match);

        graph.Rebuild();

        return matches.Count;
    }
}
