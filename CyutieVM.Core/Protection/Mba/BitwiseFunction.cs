using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>A bitwise function of two variables.</summary>
internal sealed class BitwiseFunction
{
    public BitwiseFunction(string name, bool[] table)
    {
        Name = name;
        Table = table;
    }

    public string Name { get; }

    /// <summary>Gets the function's value at each of the four assignments.</summary>
    public bool[] Table { get; }

    public EClassId Build(EGraph.EGraph graph, EClassId x, EClassId y)
    {
        return Name switch
        {
            "x" => x,
            "y" => y,
            "x&y" => Of(graph, ENodeOp.And, x, y),
            "x|y" => Of(graph, ENodeOp.Or, x, y),
            "x^y" => Of(graph, ENodeOp.Xor, x, y),
            "~x&y" => Of(graph, ENodeOp.And, Not(graph, x), y),
            "x&~y" => Of(graph, ENodeOp.And, x, Not(graph, y)),
            "~(x|y)" => Not(graph, Of(graph, ENodeOp.Or, x, y)),
            "~(x&y)" => Not(graph, Of(graph, ENodeOp.And, x, y)),
            "~(x^y)" => Not(graph, Of(graph, ENodeOp.Xor, x, y)),
            "~x" => Not(graph, x),
            "~y" => Not(graph, y),
            "~0" => graph.AddConst(Values.Value.I64(-1)),
            _ => throw new InvalidOperationException($"unknown basis function {Name}")
        };
    }

    private static EClassId Of(EGraph.EGraph graph, ENodeOp op, EClassId left, EClassId right)
    {
        return graph.Add(new ENode(op, [left, right]));
    }

    private static EClassId Not(EGraph.EGraph graph, EClassId value)
    {
        return graph.Add(new ENode(ENodeOp.Not, [value]));
    }

    public ulong Apply(ulong x, ulong y)
    {
        return Name switch
        {
            "x" => x,
            "y" => y,
            "x&y" => x & y,
            "x|y" => x | y,
            "x^y" => x ^ y,
            "~x&y" => ~x & y,
            "x&~y" => x & ~y,
            "~(x|y)" => ~(x | y),
            "~(x&y)" => ~(x & y),
            "~(x^y)" => ~(x ^ y),
            "~x" => ~x,
            "~y" => ~y,
            "~0" => ~0UL,
            _ => throw new InvalidOperationException($"unknown basis function {Name}")
        };
    }
}
