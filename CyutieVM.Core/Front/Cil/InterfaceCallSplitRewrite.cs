using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Splits a call on a framework interface that program classes implement by the receiver's type.</summary>
internal sealed class InterfaceCallSplitRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        InterfaceCallSplitter.Run(context.Module);
    }
}
