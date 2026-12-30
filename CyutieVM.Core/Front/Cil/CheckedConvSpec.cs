using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Cil;

/// <summary>The decoded form of one <c>conv.ovf.*</c> opcode.</summary>
internal readonly record struct CheckedConvSpec(int TargetBits, bool TargetSigned, bool UnsignedSource)
{
    public Width ResultWidth => TargetBits <= 32 ? Width.Int32 : Width.Int64;

    /// <summary>Gets the value subtracted from the source to make the target's range start at zero.</summary>
    public long Bias => UnsignedSource || !TargetSigned ? 0 : -(1L << (TargetBits - 1));

    /// <summary>
    ///     Gets the width of the target's range. The biased source is compared against it as an unsigned value.
    /// </summary>
    public long RangeWidth
    {
        get
        {
            if (TargetBits == 64) return long.MaxValue;
            if (UnsignedSource) return TargetSigned ? (1L << (TargetBits - 1)) - 1 : (1L << TargetBits) - 1;
            return (1L << TargetBits) - 1;
        }
    }

    /// <summary>Gets the values a floating point source must lie strictly between to truncate into the target.</summary>
    public (double Below, double Above) FloatBounds => TargetSigned
        ? (TargetBits == 64 ? Math.BitDecrement(long.MinValue) : -Math.ScaleB(1, TargetBits - 1) - 1,
            Math.ScaleB(1, TargetBits - 1))
        : (-1, Math.ScaleB(1, TargetBits));

    public bool NeedsCheck => TargetBits != 64 || TargetSigned == UnsignedSource;

    /// <summary>
    ///     Gets a value indicating whether the narrowed value is sign-extended. Every 32-bit value is held
    ///     sign-extended.
    /// </summary>
    public bool NarrowsSigned => TargetSigned || TargetBits == 32;

    public bool NeedsNarrowing => TargetBits != 64;

    public static CheckedConvSpec? FromCode(CilCode code)
    {
        return code switch
        {
            CilCode.Conv_Ovf_I1 => new CheckedConvSpec(8, true, false),
            CilCode.Conv_Ovf_U1 => new CheckedConvSpec(8, false, false),
            CilCode.Conv_Ovf_I2 => new CheckedConvSpec(16, true, false),
            CilCode.Conv_Ovf_U2 => new CheckedConvSpec(16, false, false),
            CilCode.Conv_Ovf_I4 => new CheckedConvSpec(32, true, false),
            CilCode.Conv_Ovf_U4 => new CheckedConvSpec(32, false, false),
            CilCode.Conv_Ovf_I8 or CilCode.Conv_Ovf_I => new CheckedConvSpec(64, true, false),
            CilCode.Conv_Ovf_U8 or CilCode.Conv_Ovf_U => new CheckedConvSpec(64, false, false),

            CilCode.Conv_Ovf_I1_Un => new CheckedConvSpec(8, true, true),
            CilCode.Conv_Ovf_U1_Un => new CheckedConvSpec(8, false, true),
            CilCode.Conv_Ovf_I2_Un => new CheckedConvSpec(16, true, true),
            CilCode.Conv_Ovf_U2_Un => new CheckedConvSpec(16, false, true),
            CilCode.Conv_Ovf_I4_Un => new CheckedConvSpec(32, true, true),
            CilCode.Conv_Ovf_U4_Un => new CheckedConvSpec(32, false, true),
            CilCode.Conv_Ovf_I8_Un or CilCode.Conv_Ovf_I_Un => new CheckedConvSpec(64, true, true),
            CilCode.Conv_Ovf_U8_Un or CilCode.Conv_Ovf_U_Un => new CheckedConvSpec(64, false, true),
            _ => null
        };
    }
}
