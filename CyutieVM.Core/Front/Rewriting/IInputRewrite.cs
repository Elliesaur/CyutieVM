namespace CyutieVM.Core.Front.Rewriting;

internal interface IInputRewrite
{
    bool IsEnabled(RewriteContext context)
    {
        return true;
    }

    void Apply(RewriteContext context);
}
