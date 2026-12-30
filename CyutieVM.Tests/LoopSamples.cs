namespace CyutieVM.Tests;

/// <summary>Loops that <see cref="LoopCopierTests" /> and <see cref="ProtectedLoopTests" /> copy and run.</summary>
public static class LoopSamples
{
    public static long CountsUp(int seed)
    {
        long sum = seed;
        for (var at = 0; at < 7; at++) sum = sum * 31 + at;

        return sum;
    }

    public static long CountsDown(int seed)
    {
        long sum = seed;
        for (var at = 6; at >= 0; at--) sum = sum * 31 + at;

        return sum;
    }

    public static long ReadsBackwards(int length)
    {
        var values = new int[length];
        for (var at = 0; at < length; at++) values[at] = at * at + 3;

        long sum = 1;
        for (var at = values.Length - 1; at >= 0; at--) sum = sum * 33 + values[at];

        return sum;
    }

    public static long ReadsBackwardsWithoutSign(int length)
    {
        var values = new byte[length];
        for (var at = 0u; at < length; at++) values[at] = (byte)(at * 37);

        long sum = 1;
        var left = (uint)length;
        while (left-- > 0) sum = sum * 33 + values[left];

        return sum;
    }

    public static long LeavesEarly(int length)
    {
        long sum = 0;
        for (var at = 0; at < 1000; at++)
        {
            if (at == length) break;
            if (at % 3 == 1) continue;

            sum += at * 5;
        }

        return sum;
    }

    public static long Catches(int length)
    {
        long sum = 0;
        for (var at = 0; at < length; at++)
            try
            {
                if (at % 4 == 2) throw new InvalidOperationException();

                sum += at;
            }
            catch (InvalidOperationException)
            {
                sum += 100;
            }
            finally
            {
                sum *= 3;
            }

        return sum;
    }

    public static long Swaps(int length)
    {
        long first = 1;
        long second = 2;
        for (var at = 0; at < length; at++) (first, second) = (second, first + 3 * second);

        return first ^ (second << 7);
    }

    public static long Sieves(int length)
    {
        var composite = new bool[60];
        for (var at = 2; at * at < composite.Length; at++)
            if (!composite[at])
                for (var multiple = at * at; multiple < composite.Length; multiple += at)
                    composite[multiple] = true;

        long sum = length;
        for (var at = 2; at < composite.Length; at++)
            if (!composite[at])
                sum = sum * 7 + at;

        return sum;
    }

    public static long Strides(int length)
    {
        long sum = 0;
        for (var step = 2; step < 9; step++)
            if (step != length)
                for (var at = step; at < 10; at += step)
                    sum = sum * 3 + at;

        return sum;
    }

    public static long Repeats(int length)
    {
        var text = new string('q', length) + "end";
        long sum = 0;
        foreach (var letter in text) sum = sum * 5 + letter;

        return sum;
    }
}
