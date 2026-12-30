namespace CyutieVM.Core.Front.Collections;

/// <summary>Adapts a host collection to an owned collection.</summary>
internal sealed class CustomInterfaceCollection<T> : ICustomCollection<T>, ICustomReadOnlyCollection<T>
{
    private readonly ICollection<T> _source;

    internal CustomInterfaceCollection(ICollection<T> source)
    {
        _source = source;
    }

    internal static CustomInterfaceCollection<T>? Of(ICollection<T>? source)
    {
        return source is null ? null : new CustomInterfaceCollection<T>(source);
    }

    public int Count => _source.Count;

    public bool IsReadOnly => _source.IsReadOnly;

    public void Add(T item)
    {
        _source.Add(item);
    }

    public void Clear()
    {
        _source.Clear();
    }

    public bool Contains(T item)
    {
        return _source.Contains(item);
    }

    // The host cannot write the engine's array and the elements are copied one by one with the framework's checks.
    public void CopyTo(T[] array, int arrayIndex)
    {
        if (array is null) throw new ArgumentNullException("array");
        if (arrayIndex < 0 || arrayIndex > array.Length)
            throw new ArgumentOutOfRangeException(
                "arrayIndex", "Index was out of range. Must be non-negative and less than or equal to the size of the "
                + "collection.");
        if (array.Length - arrayIndex < _source.Count)
            throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. "
                                        + "Check array index and length.");

        foreach (var item in _source) array[arrayIndex++] = item;
    }

    public bool Remove(T item)
    {
        return _source.Remove(item);
    }

    public ICustomEnumerator<T> GetEnumerator()
    {
        return new CustomInterfaceWalker<T>(_source.GetEnumerator());
    }
}
