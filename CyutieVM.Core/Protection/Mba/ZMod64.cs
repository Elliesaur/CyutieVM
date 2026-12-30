using System.Numerics;

namespace CyutieVM.Core.Protection.Mba;

internal static class ZMod64
{
    public static bool IsInvertible(ulong a)
    {
        return (a & 1) != 0;
    }

    public static ulong Inverse(ulong a)
    {
        if (!IsInvertible(a))
            throw new ArgumentException("An even value has no multiplicative inverse in Z/2^64.", nameof(a));

        var x = a;
        for (var i = 0; i < 5; i++)
            x *= 2 - a * x;
        return x;
    }

    public static int TrailingZeros(ulong a)
    {
        return BitOperations.TrailingZeroCount(a);
    }
}
