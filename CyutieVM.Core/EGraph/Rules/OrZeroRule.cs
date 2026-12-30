namespace CyutieVM.Core.EGraph.Rules;

internal sealed class OrZeroRule : AlgebraicRule
{
    public override string Name => "or-zero";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Or || node.Children.Length != 2) continue;
            if (IsConst(consts, graph, node.Children[1], 0)) matches.Add(Rewrite(cid, node.Children[0]));
            else if (IsConst(consts, graph, node.Children[0], 0)) matches.Add(Rewrite(cid, node.Children[1]));
        }

        return matches;
    }
}
