using System.Numerics;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Rules;

internal sealed class MulToShiftRule : AlgebraicRule
{
    public override string Name => "mul-to-shift";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op != ENodeOp.Mul || node.Children.Length != 2) continue;
            int? k;
            EClassId x;
            if (PowerOfTwoExponent(consts, graph, node.Children[1]) is { } k1)
            {
                k = k1;
                x = node.Children[0];
            }
            else if (PowerOfTwoExponent(consts, graph, node.Children[0]) is { } k0)
            {
                k = k0;
                x = node.Children[1];
            }
            else
            {
                continue;
            }

            matches.Add(Rewrite(cid, graph.Add(new ENode(ENodeOp.Shl, [x, graph.AddConst(Value.I64(k.Value))]))));
        }

        return matches;
    }

    private static int? PowerOfTwoExponent(IReadOnlyDictionary<EClassId, Value> consts, EGraph graph, EClassId id)
    {
        if (!consts.TryGetValue(graph.Find(id), out var v) || v.Tag != ValueTag.I64) return null;
        var c = v.AsI64();
        if (c < 2 || (c & (c - 1)) != 0) return null;
        return BitOperations.TrailingZeroCount(c);
    }
}
