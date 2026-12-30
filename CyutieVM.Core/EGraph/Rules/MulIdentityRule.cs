namespace CyutieVM.Core.EGraph.Rules;

internal sealed class MulIdentityRule : AlgebraicRule
{
    public override string Name => "mul-identity";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Mul || node.Children.Length != 2) continue;
            if (IsConst(consts, graph, node.Children[1], 1)) matches.Add(Rewrite(cid, node.Children[0]));
            else if (IsConst(consts, graph, node.Children[0], 1)) matches.Add(Rewrite(cid, node.Children[1]));
        }

        return matches;
    }
}
