
namespace CyutieVM.Core;

/// <summary>The severity of a diagnostic.</summary>
public enum DiagnosticSeverity
{
    /// <summary>The compiler did what was requested and noticed something worth reporting.</summary>
    Note,

    /// <summary>The compiler declined a requested action.</summary>
    Refusal
}
