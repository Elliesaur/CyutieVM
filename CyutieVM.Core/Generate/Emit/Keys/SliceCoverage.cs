namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Lays overlapping slices over a span of the image to have several sites read every byte.</summary>
internal static class SliceCoverage
{
    /// <summary>How many times the sites aim to read the whole span between them.</summary>
    private const int Passes = 6;

    private const int Fewest = 2;

    private const int Least = 64;

    /// <summary>
    ///     The longest slice. The runtime would compile a longer one again while it runs. It is exceeded only to keep
    ///     <see cref="Fewest" /> passes.
    /// </summary>
    private const int Most = 7168;

    /// <summary>Returns the start and length in bytes of each site's slice.</summary>
    public static (int Start, int Length)[] Lay(int length, IReadOnlyList<int> weights, IReadOnlyList<int> order)
    {
        if (length < Least)
            throw new ArgumentOutOfRangeException(nameof(length), length, "The span is too short to lay slices over.");

        var total = 0L;
        foreach (var weight in weights) total += weight;

        var whole = length & ~7;
        var needed = (long)Fewest * 2 * length / Math.Max(1, weights.Count);
        var longest = (int)Math.Min(whole, Math.Max(Most, needed) & ~7L);
        var laid = new (int Start, int Length)[weights.Count];
        var next = 0;
        foreach (var site in order)
        {
            var share = (long)Passes * length * weights[site] / total;
            var bytes = (int)Math.Clamp((share + 7) & ~7L, Least, longest);

            var start = next;
            if (start + bytes >= length)
            {
                start = length - bytes;
                next = 0;
            }
            else
            {
                next = start + bytes;
            }

            laid[site] = (start, bytes);
        }

        return laid;
    }
}
