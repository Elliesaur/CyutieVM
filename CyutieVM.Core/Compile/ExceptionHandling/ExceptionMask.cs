using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.ExceptionHandling;

/// <summary>Assigns each exception type one bit. A <c>catch</c> matches by intersection.</summary>
internal static class ExceptionMask
{
    /// <summary>The most exception types one program can raise. The sign bit is unused.</summary>
    public const int Capacity = 63;

    public const long CatchAll = -1L;

    public const long None = 0L;

    private const int DivideByZeroOrdinal = 0;

    private const int ArithmeticOrdinal = 1;

    private const int SystemOrdinal = 2;

    private const int ExceptionOrdinal = 3;

    private const int OverflowOrdinal = 4;

    private const int NullReferenceOrdinal = 5;

    private const int IndexOutOfRangeOrdinal = 6;

    private const int InvalidCastOrdinal = 7;

    private const int OutOfMemoryOrdinal = 8;

    private static int StepFor(ulong seed)
    {
        var step = (int)(seed % Capacity) | 1;
        while (step % 3 == 0 || step % 7 == 0)
            step = step % Capacity + 1;
        return step;
    }

    public static long DivideByZero(ulong seed)
    {
        return Chain(seed, DivideByZeroOrdinal, ArithmeticOrdinal, SystemOrdinal, ExceptionOrdinal);
    }

    public static long Overflow(ulong seed)
    {
        return Chain(seed, OverflowOrdinal, ArithmeticOrdinal, SystemOrdinal, ExceptionOrdinal);
    }

    public static long NullReference(ulong seed)
    {
        return Chain(seed, NullReferenceOrdinal, SystemOrdinal, ExceptionOrdinal);
    }

    public static long IndexOutOfRange(ulong seed)
    {
        return Chain(seed, IndexOutOfRangeOrdinal, SystemOrdinal, ExceptionOrdinal);
    }

    public static long InvalidCast(ulong seed)
    {
        return Chain(seed, InvalidCastOrdinal, SystemOrdinal, ExceptionOrdinal);
    }

    public static long OutOfMemory(ulong seed)
    {
        return Chain(seed, OutOfMemoryOrdinal, SystemOrdinal, ExceptionOrdinal);
    }

    public static long NameHash(string fullName)
    {
        return ExceptionNaming.Hash(fullName);
    }

    private static long Chain(ulong seed, params int[] ordinals)
    {
        var mask = None;
        foreach (var ordinal in ordinals)
            mask |= ForOrdinal(ordinal, seed);
        return mask;
    }

    public static long ForOrdinal(int ordinal, ulong seed)
    {
        if (ordinal < 0 || ordinal >= Capacity)
            throw new ArgumentOutOfRangeException(nameof(ordinal),
                $"A program can raise at most {Capacity} distinct exception types.");

        var offset = (int)(seed / Capacity % Capacity);
        return 1L << ((ordinal * StepFor(seed) + offset) % Capacity);
    }
}
