using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Rules;

internal sealed class SubSelfRule : AlgebraicRule
{
    public override string Name => "sub-self";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Sub || node.Children.Length != 2) continue;
            if (graph.Find(node.Children[0]) == graph.Find(node.Children[1]))
                matches.Add(Rewrite(cid, graph.AddConst(Value.I64(0))));
        }

        return matches;
    }
}
