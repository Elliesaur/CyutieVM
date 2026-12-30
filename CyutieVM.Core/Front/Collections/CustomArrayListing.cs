using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     An engine array of references passed as a list interface or an array of arrays viewed as a read only collection.
///     Members behave as the runtime's do.
/// </summary>
internal sealed class CustomArrayListing<T> : IList<T>, IReadOnlyList<T>
    where T : class
{
    private const string FixedSize = "Collection was of a fixed size.";
    private const string ReadOnly = "Collection is read-only.";

    private readonly T[] _items;
    private readonly bool _viewed;

    private CustomArrayListing(T[] items, bool viewed)
    {
        _items = items;
        _viewed = viewed;
    }

    public int Count => _items.Length;

    public bool IsReadOnly => true;

    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_items.Length) throw OutOfRange();

            return _items[index];
        }
        set
        {
            if (_viewed) throw new NotSupportedException(ReadOnly);
            if ((uint)index >= (uint)_items.Length) throw OutOfRange();

            _items[index] = value;
        }
    }

    public static CustomArrayListing<T>? Of(T[]? items)
    {
        return items is null ? null : new CustomArrayListing<T>(items, false);
    }

    public static CustomArrayListing<T> AsReadOnly(T[] array)
    {
        if (array is null) throw new ArgumentNullException("array");

        return new CustomArrayListing<T>(array, true);
    }

    public IEnumerator<T> GetEnumerator()
    {
        return new Walker(_items);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    // Reference comparison matches the default comparer because arrays override no Equals.
    public int IndexOf(T item)
    {
        for (var at = 0; at < _items.Length; at++)
            if (_items[at] == item)
                return at;

        return -1;
    }

    public bool Contains(T item)
    {
        return IndexOf(item) >= 0;
    }

    // The checks and their order are those of Array.Copy.
    public void CopyTo(T[] array, int arrayIndex)
    {
        if (array is null) throw new ArgumentNullException("destinationArray");
        if (arrayIndex < 0)
            throw new ArgumentOutOfRangeException(
                "destinationIndex", arrayIndex,
                "destinationIndex ('" + arrayIndex + "') must be greater than or equal to '0'.");
        if ((uint)(arrayIndex + _items.Length) > (uint)array.Length)
            throw new ArgumentException(
                "Destination array was not long enough. Check the destination index, length, and the array's lower "
                + "bounds.", "destinationArray");

        for (var at = 0; at < _items.Length; at++) array[arrayIndex + at] = _items[at];
    }

    public void Add(T item)
    {
        throw new NotSupportedException(_viewed ? ReadOnly : FixedSize);
    }

    public void Insert(int index, T item)
    {
        throw new NotSupportedException(_viewed ? ReadOnly : FixedSize);
    }

    public bool Remove(T item)
    {
        throw new NotSupportedException(_viewed ? ReadOnly : FixedSize);
    }

    public void RemoveAt(int index)
    {
        throw new NotSupportedException(_viewed ? ReadOnly : FixedSize);
    }

    public void Clear()
    {
        throw new NotSupportedException(ReadOnly);
    }

    private static ArgumentOutOfRangeException OutOfRange()
    {
        return new ArgumentOutOfRangeException(
            "index", "Index was out of range. Must be non-negative and less than the size of the collection.");
    }

    // Like the runtime's array enumerator it stays usable after Dispose and starts again on Reset.
    private sealed class Walker : IEnumerator<T>
    {
        private readonly T[] _items;
        private int _index;

        internal Walker(T[] items)
        {
            _items = items;
            _index = -1;
        }

        public T Current
        {
            get
            {
                if ((uint)_index >= (uint)_items.Length) throw new InvalidOperationException(Misplaced());

                return _items[_index];
            }
        }

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            var next = _index + 1;
            if ((uint)next < (uint)_items.Length)
            {
                _index = next;
                return true;
            }

            _index = _items.Length;
            return false;
        }

        public void Reset()
        {
            _index = -1;
        }

        public void Dispose()
        {
        }

        private string Misplaced()
        {
            return _index < 0 ? "Enumeration has not started. Call MoveNext." : "Enumeration already finished.";
        }
    }
}
