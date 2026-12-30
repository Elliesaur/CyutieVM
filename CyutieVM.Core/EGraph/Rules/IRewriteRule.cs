namespace CyutieVM.Core.EGraph.Rules;

internal interface IRewriteRule
{
    string Name { get; }

    IEnumerable<RuleMatch> Search(EGraph graph);

    void Apply(EGraph graph, RuleMatch match);
}
