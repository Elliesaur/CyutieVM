namespace CyutieVM.Core.Compile.Injection;

internal sealed class NameGenerator
{
    private readonly InjectedNameStyle _style;

    private NameGenerator(InjectedNameStyle style)
    {
        _style = style;
    }

    public static NameGenerator Meaningless { get; } = new(InjectedNameStyle.Chosen);

    /// <summary>Gets whether a declared routine keeps its declared name.</summary>
    public bool Traceable => _style == InjectedNameStyle.Traceable;

    private bool Misleads => _style == InjectedNameStyle.Misleading;

    public static NameGenerator For(KeySchedule keys, InjectedNameStyle style)
    {
        return style is InjectedNameStyle.Misleading or InjectedNameStyle.Traceable ? new NameGenerator(style) : Meaningless;
    }

    public string Of(ulong word)
    {
        return Misleads ? MisleadingName.Of(word) : WordName.Of(word);
    }
}
