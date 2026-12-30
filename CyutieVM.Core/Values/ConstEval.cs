namespace CyutieVM.Core.Values;

/// <summary>The one evaluator that folds constant integer operations.</summary>
internal static class ConstEval
{
    /// <summary>
    ///     Folds a binary operation at a width. A 32-bit fold reads the low 32 bits of each operand and sign extends
    ///     the low 32 bits of the result. Unsigned operations zero extend the operands.
    /// </summary>
    public static bool TryFoldBinary(ConstEvalOp op, Value a, Value b, int widthBits, out Value result)
    {
        if (widthBits == 64) return TryFoldBinary(op, a, b, out result);

        result = default;
        if (widthBits != 32 || a.Tag != ValueTag.I64 || b.Tag != ValueTag.I64) return false;

        // A shift by the width or more is undefined in CIL and is not folded.
        if (op is ConstEvalOp.Shl or ConstEvalOp.ShrUn && (ulong)b.AsI64() >= 32) return false;

        var unsigned = op is ConstEvalOp.ShrUn or ConstEvalOp.DivUn or ConstEvalOp.RemUn;
        if (!TryFoldBinary(op, Value.I64(Low32(a, unsigned)), Value.I64(Low32(b, unsigned)), out var wide))
            return false;

        result = Value.I64(unchecked((int)wide.AsI64()));
        return true;
    }

    public static bool TryFoldBinary(ConstEvalOp op, Value a, Value b, out Value result)
    {
        result = default;
        if (a.Tag != ValueTag.I64 || b.Tag != ValueTag.I64) return false;

        long x = a.AsI64(), y = b.AsI64();

        // Dividing the minimum value of either width by -1 overflows. It is not folded and the division faults at run
        // time.
        var overflows = y == -1 && x is long.MinValue or int.MinValue;
        long? folded = op switch
        {
            ConstEvalOp.Add => unchecked(x + y),
            ConstEvalOp.Sub => unchecked(x - y),
            ConstEvalOp.Mul => unchecked(x * y),
            ConstEvalOp.And => x & y,
            ConstEvalOp.Or => x | y,
            ConstEvalOp.Xor => x ^ y,
            ConstEvalOp.Shl => x << (int)y,
            ConstEvalOp.ShrUn => (long)((ulong)x >> (int)y),
            ConstEvalOp.Div => y == 0 || overflows ? null : x / y,
            ConstEvalOp.Rem => y == 0 || overflows ? null : x % y,
            ConstEvalOp.DivUn => y == 0 ? null : (long)((ulong)x / (ulong)y),
            ConstEvalOp.RemUn => y == 0 ? null : (long)((ulong)x % (ulong)y),
            _ => null
        };

        if (folded is null) return false;
        result = Value.I64(folded.Value);
        return true;
    }

    public static bool TryFoldTruncate(Value a, int widthBits, bool signed, out Value result)
    {
        result = default;
        if (a.Tag != ValueTag.I64) return false;

        var mask = (1L << widthBits) - 1;
        var v = a.AsI64() & mask;
        if (signed && (v & (1L << (widthBits - 1))) != 0) v -= 1L << widthBits;
        result = Value.I64(v);
        return true;
    }

    public static bool TryFoldNot(Value a, out Value result)
    {
        result = default;
        if (a.Tag != ValueTag.I64) return false;

        result = Value.I64(~a.AsI64());
        return true;
    }

    public static bool TryFoldComparison(ConstEvalComparison comparison, Value a, Value b, out Value result)
    {
        result = default;
        if (a.Tag != ValueTag.I64 || b.Tag != ValueTag.I64) return false;

        long x = a.AsI64(), y = b.AsI64();
        var holds = comparison switch
        {
            ConstEvalComparison.Equal => x == y,
            ConstEvalComparison.LessThan => x < y,
            ConstEvalComparison.GreaterThan => x > y,
            ConstEvalComparison.LessThanUnsigned => (ulong)x < (ulong)y,
            ConstEvalComparison.GreaterThanUnsigned => (ulong)x > (ulong)y,
            _ => false
        };

        result = Value.I64(holds ? 1 : 0);
        return true;
    }

    private static long Low32(Value value, bool unsigned)
    {
        return unsigned ? unchecked((uint)value.AsI64()) : unchecked((int)value.AsI64());
    }
}
