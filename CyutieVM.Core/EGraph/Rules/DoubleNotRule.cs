namespace CyutieVM.Core.EGraph.Rules;

internal sealed class DoubleNotRule : AlgebraicRule
{
    public override string Name => "double-not";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var classes = graph.Classes();
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in classes)
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Not || node.Children.Length != 1) continue;
            if (!classes.TryGetValue(graph.Find(node.Children[0]), out var innerNodes)) continue;
            foreach (var inner in innerNodes)
            {
                if (inner.Op != ENodeOp.Not || inner.Children.Length != 1) continue;
                matches.Add(Rewrite(cid, inner.Children[0]));
                break;
            }
        }

        return matches;
    }
}
