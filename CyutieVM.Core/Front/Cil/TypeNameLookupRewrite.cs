using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites constant name lookups of program types into <c>typeof</c> because the types do not ship under their
///     source names.
/// </summary>
internal sealed class TypeNameLookupRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        TypeNameLookups.Run(context.Module);
    }
}
