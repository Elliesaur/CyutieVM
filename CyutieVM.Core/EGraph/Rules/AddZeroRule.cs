namespace CyutieVM.Core.EGraph.Rules;

internal sealed class AddZeroRule : AlgebraicRule
{
    public override string Name => "add-zero";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Add || node.Children.Length != 2) continue;
            if (IsConst(consts, graph, node.Children[1], 0)) matches.Add(Rewrite(cid, node.Children[0]));
            else if (IsConst(consts, graph, node.Children[0], 0)) matches.Add(Rewrite(cid, node.Children[1]));
        }

        return matches;
    }
}
