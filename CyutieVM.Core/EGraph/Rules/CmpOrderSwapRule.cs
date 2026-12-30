namespace CyutieVM.Core.EGraph.Rules;

/// <summary>Rewrites <c>a &gt; b</c> to <c>b &lt; a</c>.</summary>
internal sealed class CmpOrderSwapRule : AlgebraicRule
{
    public override string Name => "cmp-order-swap";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Cmp || node.Aux != CmpKind.Greater || node.Children.Length != 3) continue;
            matches.Add(Rewrite(cid, graph.Add(
                new ENode(ENodeOp.Cmp, [node.Children[1], node.Children[0], node.Children[2]], aux: CmpKind.Less))));
        }

        return matches;
    }
}
