using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Sets;

/// <summary>Represents one expression over a set's own operations and the values they read.</summary>
internal sealed class SetTerm
{
    private readonly ulong _constant;
    private readonly SetTerm? _left;
    private readonly OperationDefinition? _operation;
    private readonly SetTerm? _right;

    private SetTerm(OperationDefinition? operation, SetTerm? left, SetTerm? right, bool first, ulong constant)
    {
        _operation = operation;
        _left = left;
        _right = right;
        First = first;
        _constant = constant;
        Size = operation is null ? 1 : 1 + (left?.Size ?? 0) + (right?.Size ?? 0);
    }

    public int Size { get; }

    private bool First { get; }

    private bool IsLiteral { get; init; }

    public static SetTerm Reads(bool first)
    {
        return new SetTerm(null, null, null, first, 0);
    }

    public static SetTerm Literal(ulong value)
    {
        return new SetTerm(null, null, null, false, value) { IsLiteral = true };
    }

    public static SetTerm Of(OperationDefinition operation, SetTerm left, SetTerm right)
    {
        return new SetTerm(operation, left, right, false, 0);
    }

    public (OperationDefinition Operation, bool ReadsFirstTwice)? AsSingle()
    {
        if (_operation is null || _left is null || _right is null) return null;
        if (_left._operation is not null || _right._operation is not null) return null;
        if (_left.IsLiteral || _right.IsLiteral || !_left.First) return null;

        return (_operation, _right.First);
    }

    public SetTerm WithWordsSwapped()
    {
        if (_operation is null) return IsLiteral ? this : Reads(!First);

        return new SetTerm(
            _operation, _left!.WithWordsSwapped(), _right!.WithWordsSwapped(), false, 0);
    }

    public EClassId Build(EGraph.EGraph graph, EClassId x, EClassId y)
    {
        if (_operation is null)
        {
            if (IsLiteral)
                return graph.Add(new ENode(ENodeOp.Const, [], Value.I64(unchecked((long)_constant))));

            return First ? x : y;
        }

        return _operation.Build(graph, _left!.Build(graph, x, y), _right!.Build(graph, x, y));
    }

    public ulong Apply(ulong x, ulong y)
    {
        if (_operation is null) return IsLiteral ? _constant : First ? x : y;

        return _operation.Apply(_left!.Apply(x, y), _right!.Apply(x, y));
    }

    public override string ToString()
    {
        if (_operation is null) return IsLiteral ? $"0x{_constant:X}" : First ? "x" : "y";

        return $"{_operation.Name}({_left}, {_right})";
    }
}
