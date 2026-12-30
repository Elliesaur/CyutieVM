namespace CyutieVM.Core;

/// <summary>A secret whose own strength is less than the protection built over it.</summary>
public sealed class WeakSecret : Diagnostic
{
    internal WeakSecret(SecretStrength strength)
        : base(null)
    {
        Strength = strength;
    }

    /// <summary>Gets the strength of the secret.</summary>
    public SecretStrength Strength { get; }

    /// <inheritdoc />
    public override DiagnosticSeverity Severity => DiagnosticSeverity.Note;

    /// <inheritdoc />
    public override string Message =>
        $"the secret is {Strength.Characters} characters over an alphabet of {Strength.Alphabet} and holds at most "
        + $"{Strength.UpperBoundBits:F0} bits"
        + (Strength.Repeats
            ? $" with only {Strength.DistinctCharacters} different characters"
            : string.Empty)
        + ". The guarded regions are no stronger than that.";
}
