using AsmResolver.DotNet;

namespace CyutieVM.Core;

/// <summary>Represents one decision or observation the compiler made while protecting a module.</summary>
public abstract class Diagnostic
{
    private protected Diagnostic(MethodDefinition? method)
    {
        Method = method;
    }

    /// <summary>Gets the method this concerns. It is <c>null</c> for the whole program.</summary>
    public MethodDefinition? Method { get; }

    /// <summary>Gets the severity of this diagnostic.</summary>
    public abstract DiagnosticSeverity Severity { get; }

    /// <summary>Gets a one sentence description of what happened.</summary>
    public abstract string Message { get; }

    /// <inheritdoc />
    public override string ToString()
    {
        return Method is null
            ? $"{Severity}: {Message}"
            : $"{Severity}: {Method.Name}: {Message}";
    }
}
