namespace CyutieVM.Core.Generate.Forms;

internal enum CallProtocol
{
    /// <summary>The activation loop pushes the callee and runs it on top.</summary>
    Trampolined,

    /// <summary>The loop calls the callee's walk as a host routine and continues when it returns.</summary>
    Nested,

    /// <summary>
    ///     Enters the callee's walk with a host tail call. A program that ends tail calls the walk beneath it.
    /// </summary>
    Tail
}
