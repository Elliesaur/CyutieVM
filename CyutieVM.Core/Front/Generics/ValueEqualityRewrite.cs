using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Generics;

internal sealed class ValueEqualityRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        ValueEqualityMembers.Run(context.Module);
    }
}
