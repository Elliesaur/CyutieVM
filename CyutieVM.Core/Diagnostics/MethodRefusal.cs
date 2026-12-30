using AsmResolver.DotNet;

namespace CyutieVM.Core;

/// <summary>A method the compiler declined to virtualize. It ships as renamed CLR code.</summary>
public sealed class MethodRefusal : Diagnostic
{
    internal MethodRefusal(MethodDefinition method, string originalName, string renamedTo, string reason)
        : base(method)
    {
        OriginalName = originalName;
        RenamedTo = renamedTo;
        Reason = reason;
    }

    /// <summary>Gets what the method was called before the rename.</summary>
    public string OriginalName { get; }

    /// <summary>Gets what the method is called in the artifact.</summary>
    public string RenamedTo { get; }

    /// <summary>Gets why the compiler declined to virtualize it.</summary>
    public string Reason { get; }

    /// <inheritdoc />
    public override DiagnosticSeverity Severity => DiagnosticSeverity.Refusal;

    /// <inheritdoc />
    public override string Message => $"kept as CLR code under the name {RenamedTo} because {Reason}";
}
