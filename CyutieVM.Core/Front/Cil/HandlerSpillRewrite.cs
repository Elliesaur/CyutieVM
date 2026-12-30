using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Moves stack values that merge inside a handler into locals.</summary>
internal sealed class HandlerSpillRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        StackSpill.ApplyToHandlers(context.Module, TargetEngine.MatchesHostHandlerExit(context.Options));
    }
}
