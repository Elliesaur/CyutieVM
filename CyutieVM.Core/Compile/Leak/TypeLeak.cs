namespace CyutieVM.Core.Compile.Leak;

/// <summary>Represents the types an attacker can name without any analysis.</summary>
internal sealed record TypeLeak
{
    public required IReadOnlyDictionary<TypeLeakSource, IReadOnlySet<string>> BySource { get; init; }

    public IReadOnlySet<string> Types =>
        BySource.Values.SelectMany(names => names).ToHashSet(StringComparer.Ordinal);

    public int Count => Types.Count;
}
