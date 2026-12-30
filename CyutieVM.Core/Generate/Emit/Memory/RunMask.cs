using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Masks the values of a run with a keystream derived from two key values.</summary>
internal sealed class RunMask
{
    private RunMask(int first, int step, long multiplier)
    {
        First = first;
        Step = step;
        Multiplier = multiplier;
    }

    /// <summary>Gets the ordinal of the key value that the stream starts from.</summary>
    public int First { get; }

    /// <summary>Gets the ordinal of the key value that is added at every step.</summary>
    public int Step { get; }

    /// <summary>Gets the odd multiplier of the stream.</summary>
    public long Multiplier { get; }

    public static RunMask Derive(ulong word)
    {
        var first = (int)(word % KeyWords.Offered);
        var step = (first + 1 + (int)(word / KeyWords.Offered % (KeyWords.Offered - 1))) % KeyWords.Offered;

        return new RunMask(first, step, unchecked((long)(SeededRandom.Hash(word, 1) | 1UL)));
    }

    public long[] Lock(IReadOnlyList<long> words, ulong first, ulong step)
    {
        return Apply(words, first, step);
    }

    public long[] Open(IReadOnlyList<long> held, ulong first, ulong step)
    {
        return Apply(held, first, step);
    }

    private long[] Apply(IReadOnlyList<long> words, ulong first, ulong step)
    {
        var result = new long[words.Count];
        var stream = first;
        for (var at = 0; at < result.Length; at++)
        {
            result[at] = words[at] ^ unchecked((long)stream);
            stream = unchecked(stream * (ulong)Multiplier + step);
        }

        return result;
    }
}
