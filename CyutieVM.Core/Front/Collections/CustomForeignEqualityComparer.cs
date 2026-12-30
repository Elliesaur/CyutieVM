namespace CyutieVM.Core.Front.Collections;

/// <summary>Passes an owned equality comparer to the framework while its class stays in the engine.</summary>
internal sealed class CustomForeignEqualityComparer<T> : IEqualityComparer<T>
{
    private readonly ICustomEqualityComparer<T> _owned;

    private CustomForeignEqualityComparer(ICustomEqualityComparer<T> owned)
    {
        _owned = owned;
    }

    internal static IEqualityComparer<T>? Of(ICustomEqualityComparer<T>? owned)
    {
        return owned is null ? null : new CustomForeignEqualityComparer<T>(owned);
    }

    public bool Equals(T? x, T? y)
    {
        return _owned.Equals(x!, y!);
    }

    public int GetHashCode(T obj)
    {
        return _owned.GetHashCode(obj);
    }
}
