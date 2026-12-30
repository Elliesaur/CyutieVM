namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Describes one string this build's programs use and where it is placed.</summary>
internal sealed class PooledText
{
    public PooledText(long held, long run, long characters, string text)
    {
        Reference = held;
        Run = run;
        Characters = characters;
        Text = text;
    }

    public long Reference { get; }

    /// <summary>Gets the position that stores the character count of this string.</summary>
    public long Run { get; }

    /// <summary>Gets the position the first of those characters sits at.</summary>
    public long Characters { get; }

    public string Text { get; }
}
