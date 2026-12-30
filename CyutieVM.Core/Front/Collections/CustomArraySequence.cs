namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces an array of a struct the program declares where the program uses it as a sequence interface.
/// </summary>
internal sealed class CustomArraySequence<T> : ICustomReadOnlyList<T>, ICustomList<T>
{
    private const string FixedSize = "Collection was of a fixed size.";

    private readonly T[] _items;

    internal CustomArraySequence(T[] items)
    {
        _items = items;
    }

    internal static CustomArraySequence<T>? Of(T[]? items)
    {
        if (items is null) return null;

        return new CustomArraySequence<T>(items);
    }

    int ICustomReadOnlyCollection<T>.Count => _items.Length;

    int ICustomCollection<T>.Count => _items.Length;

    // Like an array it allows element writes and no change of length.
    bool ICustomCollection<T>.IsReadOnly => true;

    T ICustomList<T>.this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_items.Length)
                throw new ArgumentOutOfRangeException(
                    "index", "Index was out of range. Must be non-negative and less than the size of the collection.");

            return _items[index];
        }
        set
        {
            if ((uint)index >= (uint)_items.Length)
                throw new ArgumentOutOfRangeException(
                    "index", "Index was out of range. Must be non-negative and less than the size of the collection.");

            _items[index] = value;
        }
    }

    int ICustomList<T>.IndexOf(T item)
    {
        return Find(item);
    }

    bool ICustomCollection<T>.Contains(T item)
    {
        return Find(item) >= 0;
    }

    void ICustomCollection<T>.CopyTo(T[] array, int arrayIndex)
    {
        if (array is null)
            throw new ArgumentNullException("array");

        if (arrayIndex < 0)
            throw new ArgumentOutOfRangeException("arrayIndex", "Non-negative number required.");

        if (array.Length - arrayIndex < _items.Length)
            throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.");

        for (var at = 0; at < _items.Length; at++)
            array[arrayIndex + at] = _items[at];
    }

    void ICustomCollection<T>.Add(T item)
    {
        throw new NotSupportedException(FixedSize);
    }

    void ICustomCollection<T>.Clear()
    {
        throw new NotSupportedException(FixedSize);
    }

    bool ICustomCollection<T>.Remove(T item)
    {
        throw new NotSupportedException(FixedSize);
    }

    void ICustomList<T>.Insert(int index, T item)
    {
        throw new NotSupportedException(FixedSize);
    }

    void ICustomList<T>.RemoveAt(int index)
    {
        throw new NotSupportedException(FixedSize);
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomArrayWalker<T>(_items);
    }

    void ICustomReadOnlyList<T>.ItemInto(int index, ref T into)
    {
        if ((uint)index >= (uint)_items.Length)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than the size of the collection.");

        var item = _items[index];
        into = item;
    }

    private int Find(T item)
    {
        for (var at = 0; at < _items.Length; at++)
            if (EqualityComparer<T>.Default.Equals(_items[at], item))
                return at;

        return -1;
    }
}
