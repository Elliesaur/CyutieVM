namespace CyutieVM.Tests;

/// <summary>
///     Routines that <see cref="TwoFacedBodyTests" /> lays over each other. Each is called with a number that it does
///     not need.
/// </summary>
public static class FacedSamples
{
    public static ulong Input;

    public static ulong Trace;

    public static ulong Mixes(ulong number)
    {
        var first = Input * 0x9E3779B97F4A7C15 ^ 77;
        var second = (first << 13) | (first >> 51);
        first = (second - Input) * 31;
        second = (second ^ first) + 5;
        Trace = Trace * 7 + first;

        return second ^ (first >> 9);
    }

    public static ulong MixesOtherwise(ulong number)
    {
        var first = (Input + 12345) ^ (Input >> 7);
        var second = first * 0xD6E8FEB86659FD93;
        Trace = Trace * 7 + second;
        first = (second >> 32) ^ (first & 0xFFFF);
        second = (first << 3) - second;

        return first + (second | 1);
    }

    public static ulong Loops(ulong number)
    {
        ulong sum = 3;
        for (var at = 0UL; at < Input % 9; at++)
            if (at % 2 == 0) sum = sum * 5 + at;
            else sum ^= at << 4;

        return sum;
    }

    public static ulong ReadsAnArray(ulong number)
    {
        var words = new ulong[6];
        for (var at = 0; at < words.Length; at++) words[at] = Input + (ulong)at * 17;

        Trace += words[3];

        return words[Input % 6] ^ words[1];
    }

    public static ulong Catches(ulong number)
    {
        ulong sum = 1;
        for (var at = 0; at < 4; at++)
            try
            {
                sum += Fails(Input + (ulong)at);
            }
            catch (InvalidOperationException problem)
            {
                sum = sum * 3 + (ulong)problem.Message.Length;
            }
            catch (ArgumentException)
            {
                sum ^= 0x55;
            }
            finally
            {
                Trace = Trace * 3 + sum;
            }

        return sum;
    }

    public static ulong Fails(ulong number)
    {
        return (number % 5) switch
        {
            1 => throw new InvalidOperationException("one left"),
            3 => throw new ArgumentException("odd"),
            _ => number * 2
        };
    }
}
