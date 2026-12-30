namespace CyutieVM.Core.Front.Collections;

/// <summary>Picks the sizes the framework's hash tables use for their arrays.</summary>
internal static class CustomPrimes
{
    private const string Sizes =
        "3 7 11 17 23 29 37 47 59 71 89 107 131 163 197 239 293 353 431 521 631 761 919 1103 1327 1597 1931 2333 "
        + "2801 3371 4049 4861 5839 7013 8419 10103 12143 14591 17519 21023 25229 30293 36353 43627 52361 62851 "
        + "75431 90523 108631 130363 156437 187751 225307 270371 324449 389357 467237 560689 672827 807403 968897 "
        + "1162687 1395263 1674319 2009191 2411033 2893249 3471899 4166287 4999559 5999471 7199369 ";

    private const int MaxLength = 0x7FFFFFC3;

    public static int GetPrime(int minimum)
    {
        if (minimum < 0)
            throw new ArgumentException(
                "Hashtable's capacity overflowed and went negative. Check load factor, capacity and the current size of the table.");

        var value = 0;
        for (var at = 0; at < Sizes.Length; at++)
        {
            var letter = Sizes[at];
            if (letter != ' ')
            {
                value = value * 10 + (letter - '0');
                continue;
            }

            if (value >= minimum) return value;

            value = 0;
        }

        for (var candidate = minimum | 1; candidate < int.MaxValue; candidate += 2)
            if (IsPrime(candidate) && (candidate - 1) % 101 != 0)
                return candidate;

        return minimum;
    }

    public static int ExpandPrime(int oldSize)
    {
        var newSize = 2 * oldSize;
        if ((uint)newSize > MaxLength && MaxLength > oldSize) return MaxLength;

        return GetPrime(newSize);
    }

    private static bool IsPrime(int candidate)
    {
        if ((candidate & 1) == 0) return candidate == 2;

        for (var divisor = 3; (long)divisor * divisor <= candidate; divisor += 2)
            if (candidate % divisor == 0)
                return false;

        return true;
    }
}
