namespace CyutieVM.Core.Generate.Emit;

/// <summary>Names the interfaces a framework reaches an engine through.</summary>
internal enum FrameworkInterface
{
    /// <summary>The face the host resumes a stopped activation through.</summary>
    Resumption,

    /// <summary>The face the host reads a stopped activation's result through.</summary>
    Completion
}
