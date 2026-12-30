using AsmResolver.DotNet;

namespace CyutieVM.Core;

/// <summary>A method the compiler declined to place at the requested depth level.</summary>
public sealed class LevelRefusal : Diagnostic
{
    internal LevelRefusal(MethodDefinition method, int level, string reason)
        : base(method)
    {
        Level = level;
        Reason = reason;
    }

    /// <summary>Gets the level requested for the method.</summary>
    public int Level { get; }

    /// <summary>Gets why the compiler declined it.</summary>
    public string Reason { get; }

    /// <inheritdoc />
    public override DiagnosticSeverity Severity => DiagnosticSeverity.Refusal;

    /// <inheritdoc />
    public override string Message => $"does not run at level {Level} because {Reason}";
}
