using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Replaces framework collections, tuples and nullables over program types with program copies.</summary>
internal sealed class ConstructedTypeRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        ConstructedTypeCloner.Run(context.Module, context.IsLibrary, context.Unselected);
    }
}
