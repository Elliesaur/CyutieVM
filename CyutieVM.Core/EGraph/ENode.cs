using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph;

/// <summary>A hash-consed operator with its child e-classes and payload.</summary>
internal readonly struct ENode : IEquatable<ENode>
{
    public ENodeOp Op { get; }

    public EClassId[] Children { get; }

    public Value Constant { get; }

    public int Aux { get; }

    public ENode(ENodeOp op, EClassId[] children, Value constant = default, int aux = 0)
    {
        Op = op;
        Children = children;
        Constant = constant;
        Aux = aux;
    }

    public bool Equals(ENode other)
    {
        if (Op != other.Op || Aux != other.Aux || !Constant.Equals(other.Constant)) return false;
        if (Children.Length != other.Children.Length) return false;
        for (var i = 0; i < Children.Length; i++)
            if (Children[i] != other.Children[i])
                return false;
        return true;
    }

    public override bool Equals(object? obj)
    {
        return obj is ENode n && Equals(n);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Op);
        hc.Add(Aux);
        hc.Add(Constant);
        foreach (var c in Children) hc.Add(c);
        return hc.ToHashCode();
    }
}
