namespace CyutieVM.Core.EGraph.Rules;

internal sealed class TruncateIdempotentRule : AlgebraicRule
{
    public override string Name => "truncate-idempotent";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var classes = graph.Classes();
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in classes)
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Truncate || node.Children.Length != 1) continue;
            if (!classes.TryGetValue(graph.Find(node.Children[0]), out var childNodes)) continue;
            foreach (var inner in childNodes)
            {
                if (inner.Op != ENodeOp.Truncate || inner.Children.Length != 1) continue;
                if (inner.Aux != node.Aux) continue;
                matches.Add(Rewrite(cid, node.Children[0]));
                break;
            }
        }

        return matches;
    }
}
