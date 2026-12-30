namespace CyutieVM.Core.EGraph.Rules;

internal sealed class OrSelfRule : AlgebraicRule
{
    public override string Name => "or-self";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Or || node.Children.Length != 2) continue;
            if (graph.Find(node.Children[0]) == graph.Find(node.Children[1]))
                matches.Add(Rewrite(cid, node.Children[0]));
        }

        return matches;
    }
}
