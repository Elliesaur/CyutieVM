namespace CyutieVM.Core.EGraph.Rules;

internal sealed class CommuteRule : AlgebraicRule
{
    public override string Name => "commute";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (!IsCommutative(node.Op) || node.Children.Length != 2) continue;
            var x = graph.Find(node.Children[0]);
            var y = graph.Find(node.Children[1]);
            if (x.Value <= y.Value) continue;
            matches.Add(Rewrite(cid, graph.Add(new ENode(node.Op, [y, x]))));
        }

        return matches;
    }

    internal static bool IsCommutative(ENodeOp op)
    {
        return op is ENodeOp.Add or ENodeOp.Mul;
    }
}
