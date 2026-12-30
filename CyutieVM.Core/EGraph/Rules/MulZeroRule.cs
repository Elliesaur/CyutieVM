using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Rules;

internal sealed class MulZeroRule : AlgebraicRule
{
    public override string Name => "mul-zero";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Mul || node.Children.Length != 2) continue;
            if (IsConst(consts, graph, node.Children[0], 0) || IsConst(consts, graph, node.Children[1], 0))
                matches.Add(Rewrite(cid, graph.AddConst(Value.I64(0))));
        }

        return matches;
    }
}
