namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's queue over a struct the program declares.</summary>
internal sealed class CustomQueue<T> : ICustomReadOnlyCollection<T>
{
    private T[] _array;
    private int _head;
    private int _tail;
    private int _size;
    private int _version;

    public CustomQueue()
    {
        _array = new T[0];
    }

    public CustomQueue(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");

        _array = new T[capacity];
    }

    public CustomQueue(T[] collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        _array = new T[collection.Length];
        for (var at = 0; at < collection.Length; at++) _array[at] = collection[at];

        _size = collection.Length;
    }

    public CustomQueue(IEnumerable<T> collection)
        : this(CustomSequence<T>.Gather(collection, "collection"))
    {
    }

    public int Count => _size;

    internal int Version => _version;

    internal T ElementAt(int offset)
    {
        return _array[(_head + offset) % _array.Length];
    }

    internal T Zero()
    {
        return default!;
    }

    /// <summary>
    ///     Copies a queue into an array in enumeration order. A <c>null</c> queue throws what the framework throws.
    /// </summary>
    internal static T[] Snapshot(CustomQueue<T> source, string name)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        return source.ToArray();
    }

    public void Clear()
    {
        _head = 0;
        _tail = 0;
        _size = 0;
        _version++;
    }

    public void Enqueue(T item)
    {
        if (_size == _array.Length) Grow(_size + 1);

        _array[_tail] = item;
        _tail = (_tail + 1) % _array.Length;
        _size++;
        _version++;
    }

    public T Dequeue()
    {
        if (_size == 0) throw new InvalidOperationException("Queue empty.");

        var removed = _array[_head];
        _head = (_head + 1) % _array.Length;
        _size--;
        _version++;
        return removed;
    }

    public bool TryDequeue(out T result)
    {
        if (_size == 0)
        {
            result = default!;
            return false;
        }

        result = Dequeue();
        return true;
    }

    public T Peek()
    {
        if (_size == 0) throw new InvalidOperationException("Queue empty.");

        return _array[_head];
    }

    public bool TryPeek(out T result)
    {
        if (_size == 0)
        {
            result = default!;
            return false;
        }

        result = _array[_head];
        return true;
    }

    public bool Contains(T item)
    {
        for (var at = 0; at < _size; at++)
            if (EqualityComparer<T>.Default.Equals(ElementAt(at), item))
                return true;

        return false;
    }

    public T[] ToArray()
    {
        var array = new T[_size];
        for (var at = 0; at < _size; at++) array[at] = ElementAt(at);

        return array;
    }

    public CustomQueueEnumerator<T> GetEnumerator()
    {
        return new CustomQueueEnumerator<T>(this, _version, Zero());
    }

    int ICustomReadOnlyCollection<T>.Count => _size;

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomQueueWalker<T>(this, _version);
    }

    private void Grow(int capacity)
    {
        var grown = 2 * _array.Length;
        if (grown < _array.Length + 4) grown = _array.Length + 4;
        if (grown < capacity) grown = capacity;

        var array = new T[grown];
        for (var at = 0; at < _size; at++) array[at] = ElementAt(at);

        _array = array;
        _head = 0;
        _tail = _size == grown ? 0 : _size;
        _version++;
    }
}
