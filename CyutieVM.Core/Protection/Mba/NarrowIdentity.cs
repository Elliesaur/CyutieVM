using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>A narrowing expressed as arithmetic.</summary>
internal static class NarrowIdentity
{
    public static EClassId? Build(EGraph.EGraph graph, EClassId value, int aux)
    {
        var (width, signed) = TruncateAux.Unpack(aux);
        if (width is not (8 or 16 or 32)) return null;

        var masked = Of(graph, ENodeOp.And, value, Constant(graph, (long)((1UL << width) - 1)));
        if (!signed) return masked;

        var sign = Of(graph, ENodeOp.And, value, Constant(graph, (long)(1UL << (width - 1))));

        return Of(graph, ENodeOp.Sub, masked, Of(graph, ENodeOp.Shl, sign, Constant(graph, 1)));
    }

    private static EClassId Of(EGraph.EGraph graph, ENodeOp op, EClassId left, EClassId right)
    {
        return graph.Add(new ENode(op, [left, right]));
    }

    private static EClassId Constant(EGraph.EGraph graph, long value)
    {
        return graph.AddConst(Value.I64(value));
    }
}
