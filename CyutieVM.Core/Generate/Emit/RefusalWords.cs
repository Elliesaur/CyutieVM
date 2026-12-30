namespace CyutieVM.Core.Generate.Emit;

/// <summary>The values an engine's refusal entry identifies its kinds by. One table serves a whole stack.</summary>
internal sealed class RefusalWords
{
    private const ulong Domain = 0x52_45_46_55_53_41_4CUL;

    private readonly Dictionary<string, long> _stated;

    private RefusalWords(Dictionary<string, long> stated, IReadOnlyList<long> every)
    {
        _stated = stated;
        Every = every;
    }

    public IReadOnlyList<long> Every { get; }

    /// <summary>Chooses a distinct nonzero value for each kind.</summary>
    public static RefusalWords Choose(ulong naming, IReadOnlyList<string> kinds)
    {
        var words = new WordStream(naming, Domain);
        Dictionary<string, long> stated = new(StringComparer.Ordinal);
        List<long> every = [];
        foreach (var kind in kinds)
        {
            long word;
            do
            {
                word = unchecked((long)words.Next());
            }
            while (word == 0 || every.Contains(word));

            if (!stated.TryAdd(kind, word))
                throw new EmissionException($"The refusal '{kind}' is named twice and is given by two values.");

            every.Add(word);
        }

        return new RefusalWords(stated, every);
    }

    /// <summary>Returns the value one kind is identified by. Throws for a kind this table has no value for.</summary>
    public long Of(string refusal)
    {
        return _stated.TryGetValue(refusal, out var word)
            ? word
            : throw new EmissionException($"This engine's entry declares no value for the refusal '{refusal}'.");
    }
}
