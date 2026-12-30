namespace CyutieVM.Core.Front.Collections;

/// <summary>Passes an owned comparer to the framework while its class stays in the engine.</summary>
internal sealed class CustomForeignComparer<T> : IComparer<T>
{
    private readonly ICustomComparer<T> _owned;

    private CustomForeignComparer(ICustomComparer<T> owned)
    {
        _owned = owned;
    }

    internal static IComparer<T>? Of(ICustomComparer<T>? owned)
    {
        return owned is null ? null : new CustomForeignComparer<T>(owned);
    }

    public int Compare(T? x, T? y)
    {
        return _owned.Compare(x!, y!);
    }
}
