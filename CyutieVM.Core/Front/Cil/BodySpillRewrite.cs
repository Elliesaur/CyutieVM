using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Moves a struct that both arms of a conditional expression leave on the stack into a local.</summary>
internal sealed class BodySpillRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        StackSpill.ApplyToBodies(context.Module);
    }
}
