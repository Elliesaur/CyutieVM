namespace CyutieVM.Core;

/// <summary>A raise the guard stripper left in the injected runtime.</summary>
public sealed class RemainingRaise : Diagnostic
{
    internal RemainingRaise(string site)
        : base(null)
    {
        Site = site;
    }

    /// <summary>Gets the member containing the raise and the exception type it constructs.</summary>
    public string Site { get; }

    /// <inheritdoc />
    public override DiagnosticSeverity Severity => DiagnosticSeverity.Note;

    /// <inheritdoc />
    public override string Message => $"the injected runtime still raises at {Site}";
}
