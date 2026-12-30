using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Rules;

internal sealed class ConstFoldRule : AlgebraicRule
{
    public override string Name => "const-fold";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var consts = ConstantClasses(graph);
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in graph.Classes())
        {
            if (consts.ContainsKey(cid)) continue;
            foreach (var node in nodes)
            {
                if (node.Op == ENodeOp.Truncate)
                {
                    if (node.Children.Length != 1) continue;
                    if (!consts.TryGetValue(graph.Find(node.Children[0]), out var src)) continue;
                    var (widthBits, signed) = TruncateAux.Unpack(node.Aux);
                    if (!ConstEval.TryFoldTruncate(src, widthBits, signed, out var truncated)) continue;
                    matches.Add(Rewrite(cid, graph.AddConst(truncated)));
                    break;
                }

                if (node.Children.Length != 2) continue;
                if (!consts.TryGetValue(graph.Find(node.Children[0]), out var a)) continue;
                if (!consts.TryGetValue(graph.Find(node.Children[1]), out var b)) continue;
                if (!TryFold(node.Op, a, b, out var folded)) continue;
                matches.Add(Rewrite(cid, graph.AddConst(folded)));
                break;
            }
        }

        return matches;
    }

    private static bool TryFold(ENodeOp op, Value a, Value b, out Value result)
    {
        result = default;
        return Map(op) is { } mapped && ConstEval.TryFoldBinary(mapped, a, b, out result);
    }

    private static ConstEvalOp? Map(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Add => ConstEvalOp.Add,
            ENodeOp.Sub => ConstEvalOp.Sub,
            ENodeOp.Mul => ConstEvalOp.Mul,
            ENodeOp.And => ConstEvalOp.And,
            ENodeOp.Or => ConstEvalOp.Or,
            ENodeOp.Xor => ConstEvalOp.Xor,
            ENodeOp.Shl => ConstEvalOp.Shl,
            ENodeOp.Shr => ConstEvalOp.ShrUn,
            ENodeOp.Div => ConstEvalOp.Div,
            ENodeOp.Rem => ConstEvalOp.Rem,
            ENodeOp.DivUn => ConstEvalOp.DivUn,
            ENodeOp.RemUn => ConstEvalOp.RemUn,
            _ => null
        };
    }
}
