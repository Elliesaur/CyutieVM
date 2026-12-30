namespace CyutieVM.Core.EGraph.Rules;

internal sealed class CmpEqualCommuteRule : AlgebraicRule
{
    public override string Name => "cmp-equal-commute";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Cmp || node.Aux != CmpKind.Equal || node.Children.Length != 3) continue;
            var a = graph.Find(node.Children[0]);
            var b = graph.Find(node.Children[1]);
            if (a.Value <= b.Value) continue;
            matches.Add(Rewrite(cid,
                graph.Add(new ENode(ENodeOp.Cmp, [b, a, node.Children[2]], aux: CmpKind.Equal))));
        }

        return matches;
    }
}
