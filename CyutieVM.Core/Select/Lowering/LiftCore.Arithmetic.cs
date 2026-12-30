using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class LiftCore
{
    internal EClassId EmitBinary(ENodeOp op, EClassId a, EClassId b)
    {
        return Graph.Add(new ENode(op, [a, b]));
    }

    /// <summary>Inserts a signed division or remainder.</summary>
    internal EClassId EmitDivRem(ENodeOp op, EClassId a, EClassId b, int widthBits)
    {
        return Graph.Add(new ENode(op, [a, b], aux: widthBits));
    }

    internal EClassId EmitTruncate(EClassId value, int widthBits, bool signed)
    {
        return Graph.Add(new ENode(ENodeOp.Truncate, [value], aux: TruncateAux.Pack(widthBits, signed)));
    }

    internal EClassId TruncateIfInt32(EClassId result, Width width)
    {
        return width == Width.Int32 ? EmitTruncate(result, 32, true) : result;
    }

    internal EClassId EmitShiftRightUnsigned(EClassId a, Width aw, EClassId b)
    {
        var left = aw == Width.Int32 ? EmitTruncate(a, 32, false) : a;
        var result = EmitBinary(ENodeOp.Shr, left, b);
        return TruncateIfInt32(result, aw);
    }

    internal EClassId EmitChecked(ENodeOp op, EClassId a, EClassId b, int widthBits)
    {
        return PinFaulting(Graph.Add(new ENode(op, [a, b], aux: widthBits)));
    }

    internal EClassId EmitCheckedUnsigned(ENodeOp op, EClassId a, EClassId b, int widthBits)
    {
        var narrow = widthBits == 32;
        var left = narrow ? EmitTruncate(a, 32, false) : a;
        var right = narrow ? EmitTruncate(b, 32, false) : b;
        var ceiling = EmitConst(Value.I64(0xFFFFFFFFL));

        EClassId result;
        EClassId overflowed;
        switch (op)
        {
            case ENodeOp.Add:
                result = EmitBinary(ENodeOp.Add, left, right);
                overflowed = narrow
                    ? EmitUnsignedLessValue(ceiling, result)
                    : EmitUnsignedLessValue(result, left);
                break;

            case ENodeOp.Sub:
                result = EmitBinary(ENodeOp.Sub, left, right);
                overflowed = EmitUnsignedLessValue(left, right);
                break;

            case ENodeOp.Mul when narrow:
                result = EmitBinary(ENodeOp.Mul, left, right);
                overflowed = EmitUnsignedLessValue(ceiling, result);
                break;

            default:
                throw new NotSupportedException(
                    $"{op} at {widthBits} bits is not an unsigned checked operation this lowering builds.");
        }

        if (!DisableChecks)
            Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [overflowed, Effect],
                aux: (int)SynthesizedFault.Overflow));

        return narrow ? EmitTruncate(result, 32, true) : result;
    }

    internal EClassId EmitCheckedConvert(EClassId value, CheckedConvSpec spec)
    {
        if (!DisableChecks && spec.NeedsCheck)
        {
            var biased = spec.Bias == 0
                ? value
                : EmitBinary(ENodeOp.Sub, value, EmitConst(Value.I64(spec.Bias)));
            var outOfRange = EmitUnsignedLessValue(EmitConst(Value.I64(spec.RangeWidth)), biased);
            Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [outOfRange, Effect],
                aux: (int)SynthesizedFault.Overflow));
        }

        return spec.NeedsNarrowing ? EmitTruncate(value, spec.TargetBits, spec.NarrowsSigned) : value;
    }

    /// <summary>
    ///     Inserts a checked conversion from floating point that faults for a NaN or an out of range truncation.
    /// </summary>
    internal EClassId EmitCheckedConvertFromFloat(EClassId value, CheckedConvSpec spec)
    {
        if (!DisableChecks)
        {
            // An ordered comparison is false for a NaN and a NaN is therefore out of range.
            var (below, above) = spec.FloatBounds;
            var inRange = Graph.Add(new ENode(ENodeOp.And,
            [
                EmitFloatOp(FloatOp.CompareGreater, value, EmitConst(Value.F64(below))),
                EmitFloatOp(FloatOp.CompareLess, value, EmitConst(Value.F64(above)))
            ]));
            var outOfRange = EmitBinary(ENodeOp.Sub, EmitConst(Value.I64(1)), inRange);
            Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [outOfRange, Effect],
                aux: (int)SynthesizedFault.Overflow));
        }

        if (spec is { TargetBits: 64, TargetSigned: false })
        {
            // A value at or above 2^63 has no signed truncation. The top half is subtracted before the conversion and
            // restored after it.
            var half = EmitConst(Value.F64(Math.ScaleB(1, 63)));
            var high = EmitFloatOp(FloatOp.CompareLess, value, half);
            var lowered = EmitFloatOp(FloatOp.ToInt64, EmitFloatOp(FloatOp.Sub, value, half));
            var restored = EmitBinary(ENodeOp.Xor, lowered, EmitConst(Value.I64(long.MinValue)));
            return EmitSelect(high, EmitFloatOp(FloatOp.ToInt64, value), restored);
        }

        var truncated = EmitFloatOp(FloatOp.ToInt64, value);
        return spec.NeedsNarrowing ? EmitTruncate(truncated, spec.TargetBits, spec.NarrowsSigned) : truncated;
    }

    internal EClassId EmitShiftRightArithmetic(EClassId a, EClassId b)
    {
        var bias = EmitBinary(ENodeOp.Shr, EmitConst(Value.I64(long.MinValue)), b);
        var logical = EmitBinary(ENodeOp.Shr, a, b);
        return EmitBinary(ENodeOp.Sub, EmitBinary(ENodeOp.Xor, logical, bias), bias);
    }

    internal EClassId EmitDivideUnsigned(ENodeOp op, EClassId a, EClassId b, Width width)
    {
        var narrow = width == Width.Int32;
        var left = narrow ? EmitTruncate(a, 32, false) : a;
        var right = narrow ? EmitTruncate(b, 32, false) : b;
        return TruncateIfInt32(PinFaulting(EmitBinary(op, left, right)), width);
    }

    /// <summary>Inserts a Not or a Neg.</summary>
    internal EClassId EmitUnary(ENodeOp op, EClassId a)
    {
        return op switch
        {
            ENodeOp.Not => Graph.Add(new ENode(ENodeOp.Not, [a])),
            ENodeOp.Sub => Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(0)), a])),
            _ => throw new NotSupportedException($"EmitUnary does not support {op}.")
        };
    }
}
