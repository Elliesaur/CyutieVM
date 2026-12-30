using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Rules;

internal sealed class AndZeroRule : AlgebraicRule
{
    public override string Name => "and-zero";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.And || node.Children.Length != 2) continue;
            if (IsConst(consts, graph, node.Children[0], 0) || IsConst(consts, graph, node.Children[1], 0))
                matches.Add(Rewrite(cid, graph.AddConst(Value.I64(0))));
        }

        return matches;
    }
}
