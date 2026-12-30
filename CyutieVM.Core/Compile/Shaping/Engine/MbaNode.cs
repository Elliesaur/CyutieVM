using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     One node of an expression over two values that computes the same value as the operator it replaces.
/// </summary>
internal sealed class MbaNode
{
    private readonly MbaNode? _left;
    private readonly MbaNode? _right;

    private MbaNode(MbaOp op, int leaf, long constant, MbaNode? left, MbaNode? right)
    {
        Op = op;
        Leaf = leaf;
        Constant = constant;
        _left = left;
        _right = right;
    }

    public MbaOp Op { get; }

    public int Leaf { get; }

    public long Constant { get; }

    /// <summary>Gets how many nodes the tree contains. A shared subtree counts once for each use.</summary>
    public int Size => 1 + (_left?.Size ?? 0) + (_right?.Size ?? 0);

    public bool ReadsKey => Op is MbaOp.Key || (_left?.ReadsKey ?? false) || (_right?.ReadsKey ?? false);

    /// <summary>
    ///     Gets whether the tree contains a product of two values that the expression does not state outright.
    /// </summary>
    public bool Nonlinear =>
        (Op is MbaOp.Multiply && Left.Op is not MbaOp.Constant && Right.Op is not MbaOp.Constant)
        || (_left?.Nonlinear ?? false)
        || (_right?.Nonlinear ?? false);

    private MbaNode Left => _left ?? throw new InvalidOperationException($"A {Op} node has no left operand.");

    private MbaNode Right => _right ?? throw new InvalidOperationException($"A {Op} node has no right operand.");

    public static MbaNode Of(int leaf)
    {
        if (leaf is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(leaf), leaf, "An operator reads two values.");

        return new MbaNode(MbaOp.Leaf, leaf, 0, null, null);
    }

    /// <summary>Creates a node that reads a key value. It evaluates to the value the compile believes it has.</summary>
    public static MbaNode Key(int slot, ulong believed)
    {
        if (slot is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A form uses two key values.");

        return new MbaNode(MbaOp.Key, 2 + slot, unchecked((long)believed), null, null);
    }

    public static MbaNode Number(long value)
    {
        return new MbaNode(MbaOp.Constant, 0, value, null, null);
    }

    public static MbaNode Unary(MbaOp op, MbaNode operand)
    {
        if (op is not (MbaOp.Not or MbaOp.Negate))
            throw new ArgumentException("This operator reads two operands.", nameof(op));

        return new MbaNode(op, 0, 0, operand, null);
    }

    public static MbaNode Binary(MbaOp op, MbaNode left, MbaNode right)
    {
        if (op is MbaOp.Leaf or MbaOp.Constant or MbaOp.Not or MbaOp.Negate)
            throw new ArgumentException("This operator does not read two operands.", nameof(op));

        return new MbaNode(op, 0, 0, left, right);
    }

    public ulong Evaluate(ulong first, ulong second, ulong mask)
    {
        switch (Op)
        {
            case MbaOp.Leaf:
                return (Leaf == 0 ? first : second) & mask;

            case MbaOp.Constant:
            case MbaOp.Key:
                return unchecked((ulong)Constant) & mask;

            case MbaOp.Not:
                return ~Left.Evaluate(first, second, mask) & mask;

            case MbaOp.Negate:
                return unchecked(0UL - Left.Evaluate(first, second, mask)) & mask;

            case MbaOp.ShiftLeft:
                return (Left.Evaluate(first, second, mask) << (int)Right.Constant) & mask;
        }

        var left = Left.Evaluate(first, second, mask);
        var right = Right.Evaluate(first, second, mask);

        return Op switch
        {
            MbaOp.Add => unchecked(left + right) & mask,
            MbaOp.Subtract => unchecked(left - right) & mask,
            MbaOp.And => left & right,
            MbaOp.Or => left | right,
            MbaOp.Xor => left ^ right,
            MbaOp.Multiply => unchecked(left * right) & mask,
            _ => throw new InvalidOperationException($"No evaluation is defined for {Op}.")
        };
    }

    public void Write(List<CilInstruction> into, IReadOnlyList<MbaLeaf> leaves, bool wide)
    {
        switch (Op)
        {
            case MbaOp.Leaf:
            case MbaOp.Key:
                leaves[Leaf].Load(into);

                return;

            case MbaOp.Constant:
                into.Add(wide
                    ? new CilInstruction(CilOpCodes.Ldc_I8, Constant)
                    : new CilInstruction(CilOpCodes.Ldc_I4, unchecked((int)Constant)));

                return;

            case MbaOp.Not:
                Left.Write(into, leaves, wide);
                into.Add(new CilInstruction(CilOpCodes.Not));

                return;

            case MbaOp.Negate:
                Left.Write(into, leaves, wide);
                into.Add(new CilInstruction(CilOpCodes.Neg));

                return;

            case MbaOp.ShiftLeft:
                Left.Write(into, leaves, wide);
                into.Add(new CilInstruction(CilOpCodes.Ldc_I4, (int)Right.Constant));
                into.Add(new CilInstruction(CilOpCodes.Shl));

                return;
        }

        Left.Write(into, leaves, wide);
        Right.Write(into, leaves, wide);
        into.Add(new CilInstruction(Op switch
        {
            MbaOp.Add => CilOpCodes.Add,
            MbaOp.Subtract => CilOpCodes.Sub,
            MbaOp.And => CilOpCodes.And,
            MbaOp.Or => CilOpCodes.Or,
            MbaOp.Xor => CilOpCodes.Xor,
            MbaOp.Multiply => CilOpCodes.Mul,
            _ => throw new InvalidOperationException($"No instruction is defined for {Op}.")
        }));
    }
}
