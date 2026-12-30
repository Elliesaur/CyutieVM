using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites an interpolated string appended to a string builder into the shape
///     <see cref="InterpolatedStringRewrite" /> lowers.
/// </summary>
internal sealed class BuilderInterpolationRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        BuilderInterpolations.Run(context.Module);
    }
}
