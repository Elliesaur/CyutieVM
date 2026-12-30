using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces delegate types that return a program struct with ones that return through a managed pointer. A
///     library's public delegate types are kept.
/// </summary>
internal sealed class StructReturnDelegateRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        StructReturnDelegates.Run(context.Module, context.IsLibrary);
    }
}
