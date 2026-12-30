using CyutieVM.Core.Values;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ConstEvalTests
{
    private static readonly int[] Operands =
        [int.MinValue, int.MinValue + 1, -65536, -3, -1, 0, 1, 2, 3, 31, 65535, int.MaxValue - 1, int.MaxValue];

    [Fact]
    public void AThirtyTwoBitFoldAgreesWithTheInstruction()
    {
        foreach (var x in Operands)
        foreach (var y in Operands)
        {
            Agrees(ConstEvalOp.Add, x, y, unchecked(x + y));
            Agrees(ConstEvalOp.Sub, x, y, unchecked(x - y));
            Agrees(ConstEvalOp.Mul, x, y, unchecked(x * y));
            Agrees(ConstEvalOp.And, x, y, x & y);
            Agrees(ConstEvalOp.Or, x, y, x | y);
            Agrees(ConstEvalOp.Xor, x, y, x ^ y);
            if (y is >= 0 and < 32)
            {
                Agrees(ConstEvalOp.Shl, x, y, x << y);
                Agrees(ConstEvalOp.ShrUn, x, y, unchecked((int)((uint)x >> y)));
            }

            if (y != 0 && !(x == int.MinValue && y == -1))
            {
                Agrees(ConstEvalOp.Div, x, y, x / y);
                Agrees(ConstEvalOp.Rem, x, y, x % y);
            }

            if (y != 0)
            {
                Agrees(ConstEvalOp.DivUn, x, y, unchecked((int)((uint)x / (uint)y)));
                Agrees(ConstEvalOp.RemUn, x, y, unchecked((int)((uint)x % (uint)y)));
            }
        }
    }

    [Fact]
    public void AThirtyTwoBitFoldLeavesWhatCilLeavesToRunTime()
    {
        Assert.False(ConstEval.TryFoldBinary(ConstEvalOp.Shl, Value.I64(1), Value.I64(32), 32, out _));
        Assert.False(ConstEval.TryFoldBinary(ConstEvalOp.Div, Value.I64(int.MinValue), Value.I64(-1), 32, out _));
        Assert.False(ConstEval.TryFoldBinary(ConstEvalOp.Rem, Value.I64(5), Value.I64(0), 32, out _));
    }

    private static void Agrees(ConstEvalOp op, int x, int y, int expected)
    {
        Assert.True(ConstEval.TryFoldBinary(op, Value.I64(x), Value.I64(y), 32, out var folded), $"{op} {x} {y}");
        Assert.Equal((long)expected, folded.AsI64());
    }
}
