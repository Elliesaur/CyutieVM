namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's stack over a struct the program declares.</summary>
internal sealed class CustomStack<T> : ICustomReadOnlyCollection<T>
{
    private T[] _array;
    private int _size;
    private int _version;

    public CustomStack()
    {
        _array = new T[0];
    }

    public CustomStack(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");

        _array = new T[capacity];
    }

    public CustomStack(T[] collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        _array = new T[collection.Length];
        for (var at = 0; at < collection.Length; at++) _array[at] = collection[at];

        _size = collection.Length;
    }

    public CustomStack(IEnumerable<T> collection)
        : this(CustomSequence<T>.Gather(collection, "collection"))
    {
    }

    public int Count => _size;

    internal int Version => _version;

    internal T ElementAt(int index)
    {
        return _array[index];
    }

    internal T Zero()
    {
        return default!;
    }

    /// <summary>
    ///     Copies a stack into an array in enumeration order. A <c>null</c> stack throws what the framework throws.
    /// </summary>
    internal static T[] Snapshot(CustomStack<T> source, string name)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        return source.ToArray();
    }

    public void Clear()
    {
        _version++;
        _size = 0;
    }

    public void Push(T item)
    {
        if (_size == _array.Length)
        {
            var array = new T[_array.Length == 0 ? 4 : 2 * _array.Length];
            for (var at = 0; at < _size; at++) array[at] = _array[at];
            _array = array;
        }

        _array[_size] = item;
        _size++;
        _version++;
    }

    public T Pop()
    {
        if (_size == 0) throw new InvalidOperationException("Stack empty.");

        _version++;
        _size--;
        return _array[_size];
    }

    public bool TryPop(out T result)
    {
        if (_size == 0)
        {
            result = default!;
            return false;
        }

        result = Pop();
        return true;
    }

    public T Peek()
    {
        if (_size == 0) throw new InvalidOperationException("Stack empty.");

        return _array[_size - 1];
    }

    public bool TryPeek(out T result)
    {
        if (_size == 0)
        {
            result = default!;
            return false;
        }

        result = _array[_size - 1];
        return true;
    }

    public bool Contains(T item)
    {
        for (var at = _size - 1; at >= 0; at--)
            if (EqualityComparer<T>.Default.Equals(_array[at], item))
                return true;

        return false;
    }

    public T[] ToArray()
    {
        var array = new T[_size];
        for (var at = 0; at < _size; at++) array[at] = _array[_size - at - 1];

        return array;
    }

    public CustomStackEnumerator<T> GetEnumerator()
    {
        return new CustomStackEnumerator<T>(this, _version, Zero());
    }

    int ICustomReadOnlyCollection<T>.Count => _size;

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomStackWalker<T>(this, _version);
    }
}
