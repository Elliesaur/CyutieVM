using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Sets;

/// <summary>Represents an expression over two values that a chosen operation computes.</summary>
internal sealed class Term
{
    private const int WholeWord = 64;

    private readonly ulong _constant;
    private readonly bool _first;
    private readonly Term? _left;
    private readonly ENodeOp? _op;
    private readonly Term? _right;

    private Term(ENodeOp? op, Term? left, Term? right, bool first, ulong constant)
    {
        _op = op;
        _left = left;
        _right = right;
        _first = first;
        _constant = constant;
        Size = op is null ? 1 : 1 + (left?.Size ?? 0) + (right?.Size ?? 0);
    }

    public int Size { get; }

    public FlagRule Leaves
    {
        get
        {
            if (_op is not (ENodeOp.Add or ENodeOp.Sub)) return FlagRule.None;
            if (_left is not { _op: null, IsLiteral: false, _first: true }) return FlagRule.None;
            if (_right is not { _op: null, IsLiteral: false, _first: false }) return FlagRule.None;

            return _op is ENodeOp.Add ? FlagRule.Additive : FlagRule.Subtractive;
        }
    }

    public bool IsLiteral { get; private init; }

    public ENodeOp? Operation => _op;

    public Term? Left => _left;

    public Term? Right => _right;

    public ulong Constant => _constant;

    public bool First => _first;

    public static Term Reads(bool first)
    {
        return new Term(null, null, null, first, 0);
    }

    public static Term Literal(ulong value)
    {
        return new Term(null, null, null, false, value) { IsLiteral = true };
    }

    public static Term Of(ENodeOp op, Term left)
    {
        return new Term(op, left, null, false, 0);
    }

    public static Term Of(ENodeOp op, Term left, Term right)
    {
        return new Term(op, left, right, false, 0);
    }

    public EClassId Build(EGraph.EGraph graph, EClassId x, EClassId y)
    {
        if (_op is null)
        {
            if (IsLiteral) return graph.Add(new ENode(ENodeOp.Const, [], Value.I64(unchecked((long)_constant))));

            return _first ? x : y;
        }

        var left = _left!.Build(graph, x, y);

        // A division records its width because a narrower one overflows where a full width one does not.
        var aux = _op.Value is ENodeOp.Div or ENodeOp.Rem or ENodeOp.DivUn or ENodeOp.RemUn
            ? WholeWord
            : 0;

        return _right is null
            ? graph.Add(new ENode(_op.Value, [left], aux: aux))
            : graph.Add(new ENode(_op.Value, [left, _right.Build(graph, x, y)], aux: aux));
    }

    public ulong Apply(ulong x, ulong y)
    {
        if (_op is null) return IsLiteral ? _constant : _first ? x : y;

        var left = _left!.Apply(x, y);
        if (_op == ENodeOp.Not) return ~left;

        var right = _right!.Apply(x, y);

        return _op switch
        {
            ENodeOp.Add => unchecked(left + right),
            ENodeOp.Sub => unchecked(left - right),
            ENodeOp.Mul => unchecked(left * right),
            ENodeOp.And => left & right,
            ENodeOp.Or => left | right,
            ENodeOp.Xor => left ^ right,
            ENodeOp.Shl => left << (int)(right & 63),
            ENodeOp.Shr => left >> (int)(right & 63),
            ENodeOp.DivUn => left / right,
            ENodeOp.RemUn => left % right,
            ENodeOp.Div => unchecked((ulong)((long)left / (long)right)),
            ENodeOp.Rem => unchecked((ulong)((long)left % (long)right)),
            _ => throw new NotSupportedException(
                $"A chosen term holds {_op} but no chosen operation is built from it.")
        };
    }

    /// <summary>Determines by shape whether this term equals the second value when the first is zero.</summary>
    public bool PassesSecond()
    {
        return Reduced(true) is { _op: null, IsLiteral: false, _first: false };
    }

    /// <summary>Determines by shape whether this term is zero when the second value is zero.</summary>
    public bool VanishesWithSecond()
    {
        return Reduced(false) is { _op: null, IsLiteral: true, _constant: 0 };
    }

    private Term Reduced(bool firstIsNothing)
    {
        if (_op is null)
            return !IsLiteral && _first == firstIsNothing ? Literal(0) : this;

        var left = _left!.Reduced(firstIsNothing);
        if (_right is null)
        {
            if (left.IsLiteral) return Literal(~left._constant);

            return left._op is ENodeOp.Not ? left._left! : Of(_op.Value, left);
        }

        var right = _right.Reduced(firstIsNothing);
        var divides = _op.Value is ENodeOp.Div or ENodeOp.Rem or ENodeOp.DivUn or ENodeOp.RemUn;
        if (left.IsLiteral && right.IsLiteral && !(divides && right._constant == 0))
            return Literal(Of(_op.Value, left, right).Apply(0, 0));

        var leftIs = left.IsLiteral ? left._constant : (ulong?)null;
        var rightIs = right.IsLiteral ? right._constant : (ulong?)null;

        return _op.Value switch
        {
            ENodeOp.Add or ENodeOp.Or or ENodeOp.Xor when leftIs == 0 => right,
            ENodeOp.Add or ENodeOp.Or or ENodeOp.Xor or ENodeOp.Sub when rightIs == 0 => left,
            ENodeOp.And or ENodeOp.Mul when leftIs == 0 || rightIs == 0 => Literal(0),
            ENodeOp.And when leftIs == ulong.MaxValue => right,
            ENodeOp.And when rightIs == ulong.MaxValue => left,
            ENodeOp.Mul when leftIs == 1 => right,
            ENodeOp.Mul when rightIs == 1 => left,
            ENodeOp.Shl or ENodeOp.Shr when rightIs is { } places && (places & 63) == 0 => left,
            ENodeOp.Shl or ENodeOp.Shr when leftIs == 0 => Literal(0),
            _ => Of(_op.Value, left, right)
        };
    }

    public override string ToString()
    {
        if (_op is null) return IsLiteral ? $"0x{_constant:X}" : _first ? "x" : "y";

        return _right is null ? $"{NameOf(_op.Value)}({_left})" : $"{NameOf(_op.Value)}({_left}, {_right})";
    }

    private static string NameOf(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Add => "add",
            ENodeOp.DivUn => "divu",
            ENodeOp.RemUn => "remu",
            ENodeOp.Div => "div",
            ENodeOp.Rem => "rem",
            ENodeOp.Sub => "sub",
            ENodeOp.Mul => "mul",
            ENodeOp.And => "and",
            ENodeOp.Or => "or",
            ENodeOp.Xor => "xor",
            ENodeOp.Not => "not",
            ENodeOp.Shl => "shl",
            ENodeOp.Shr => "shr",
            _ => op.ToString().ToLowerInvariant()
        };
    }
}
