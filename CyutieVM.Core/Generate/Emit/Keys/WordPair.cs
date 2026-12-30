namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Two key values and the function that relates them.</summary>
internal sealed class WordPair
{
    public WordPair(int first, int second, Correlation relation)
    {
        First = first;
        Second = second;
        Relation = relation;
    }

    /// <summary>Gets the ordinal of the word the function is applied to.</summary>
    public int First { get; }

    /// <summary>Gets the ordinal of the word the function produces.</summary>
    public int Second { get; }

    public Correlation Relation { get; }
}
