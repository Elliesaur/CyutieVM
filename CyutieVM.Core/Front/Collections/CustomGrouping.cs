namespace CyutieVM.Core.Front.Collections;

/// <summary>The elements that share one key in sequence order.</summary>
internal sealed class CustomGrouping<TKey, T> : ICustomGrouping<TKey, T>
{
    private readonly List<T> _items = new();

    internal CustomGrouping(TKey key)
    {
        Key = key;
    }

    public TKey Key { get; }

    internal void Add(T item)
    {
        _items.Add(item);
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomArrayWalker<T>(_items.ToArray());
    }
}
