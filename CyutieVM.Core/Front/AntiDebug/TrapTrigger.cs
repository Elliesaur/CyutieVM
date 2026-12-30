using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Picks the few inputs that spring one trap.</summary>
internal sealed class TrapTrigger
{
    private readonly long _offset;
    private readonly long _factor;
    private readonly int _shift;

    private TrapTrigger(long offset, long factor, int shift)
    {
        _offset = offset;
        _factor = factor;
        _shift = shift;
    }

    /// <summary>Chooses a trigger that one input in two to the power of <paramref name="bits" /> springs.</summary>
    public static TrapTrigger Choose(int bits, Random draw)
    {
        while (true)
        {
            var trigger = new TrapTrigger(draw.NextInt64(), (long)((ulong)draw.NextInt64() | 1UL), 64 - bits);

            // The inputs that anybody tries first have to look right.
            if (!trigger.Springs(0) && !trigger.Springs(1) && !trigger.Springs(-1)) return trigger;
        }
    }

    public bool Springs(long input)
    {
        return (ulong)unchecked((input ^ _offset) * _factor) >> _shift == 0;
    }

    /// <summary>Writes the code that leaves all bits set for an input that springs the trap or zero.</summary>
    public IEnumerable<CilInstruction> Write(CilLocalVariable input)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldloc, input),
            new CilInstruction(CilOpCodes.Ldc_I8, _offset),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Ldc_I8, _factor),
            new CilInstruction(CilOpCodes.Mul),
            new CilInstruction(CilOpCodes.Ldc_I4, _shift),
            new CilInstruction(CilOpCodes.Shr_Un),
            new CilInstruction(CilOpCodes.Ldc_I8, 1L),
            new CilInstruction(CilOpCodes.Sub),
            new CilInstruction(CilOpCodes.Ldc_I4, 63),
            new CilInstruction(CilOpCodes.Shr)
        ];
    }
}
