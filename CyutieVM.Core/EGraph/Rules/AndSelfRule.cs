namespace CyutieVM.Core.EGraph.Rules;

internal sealed class AndSelfRule : AlgebraicRule
{
    public override string Name => "and-self";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.And || node.Children.Length != 2) continue;
            if (graph.Find(node.Children[0]) == graph.Find(node.Children[1]))
                matches.Add(Rewrite(cid, node.Children[0]));
        }

        return matches;
    }
}
