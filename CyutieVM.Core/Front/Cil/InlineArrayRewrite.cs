using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites the stack buffers C# builds to pass arguments as spans.</summary>
internal sealed class InlineArrayRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        InlineArrayBuffers.Run(context.Module);
    }
}
