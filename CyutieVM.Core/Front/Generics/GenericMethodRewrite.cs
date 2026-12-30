using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Generics;

internal sealed class GenericMethodRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        GenericMethodInstantiations.Run(context.Module, context.IsLibrary);
    }
}
