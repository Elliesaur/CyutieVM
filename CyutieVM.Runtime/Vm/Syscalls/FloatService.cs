using CyutieVM.Core.Values;

namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>Performs the floating point operations that a machine with eight integer opcodes cannot.</summary>
public static class FloatService
{
    /// <summary>Registers the service as the runtime's floating point arithmetic.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="port" /> is <c>null</c>.</exception>
    public static void RegisterInto(Port port)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
#endif

        port.Register(port.Numbering.FloatArithmetic, new Call(Perform));
    }

    private static long Perform(Port port, long[] arguments)
    {
        var op = (FloatOp)arguments[0];
        var first = BitConverter.Int64BitsToDouble(arguments[1]);
        var second = BitConverter.Int64BitsToDouble(arguments[2]);

        return op switch
        {
            FloatOp.Add => Bits(first + second),
            FloatOp.Sub => Bits(first - second),
            FloatOp.Mul => Bits(first * second),
            FloatOp.Div => Bits(first / second),
            FloatOp.Rem => Bits(first % second),
            FloatOp.Neg => Bits(-first),

            FloatOp.FromInt64 => Bits(arguments[1]),
            FloatOp.FromUInt64 => Bits(unchecked((ulong)arguments[1])),
            FloatOp.ToSingle => Bits((float)first),
            FloatOp.ToInt64 => ToInt64(first),

            FloatOp.CompareEqual => Bit(first == second),
            FloatOp.CompareLess => Bit(first < second),
            FloatOp.CompareGreater => Bit(first > second),
            FloatOp.CompareLessUnordered => Bit(!(first >= second)),
            FloatOp.CompareGreaterUnordered => Bit(!(first <= second)),
            FloatOp.IsFinite => Bit(!double.IsNaN(first) && !double.IsInfinity(first)),

#if VMGUARDS
                _ => throw new NotSupportedException(
                    $"Floating point operation code {(int)op} is outside the set this service performs. "
                    + "The compiler and the runtime disagree about the operations.")
#else
            _ => 0
#endif
        };
    }

    private static long Bits(double value)
    {
        return BitConverter.DoubleToInt64Bits(value);
    }

    private static long ToInt64(double value)
    {
        return unchecked((long)value);
    }

    private static long Bit(bool held)
    {
        return held ? 1 : 0;
    }
}
