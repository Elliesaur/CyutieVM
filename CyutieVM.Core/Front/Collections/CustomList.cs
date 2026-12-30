namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's list over a struct the program declares.</summary>
internal sealed class CustomList<T> : ICustomReadOnlyList<T>, ICustomList<T>
{
    private const string BadRange =
        "Offset and length were out of bounds for the array or count is greater than the number of elements "
        + "from index to the end of the source collection.";

    private T[] _items;
    private T[] _keys;
    private T[] _scratch;
    private int _size;
    private int _version;

    public CustomList()
    {
        _items = new T[0];
        _keys = new T[0];
        _scratch = new T[0];
    }

    public CustomList(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");

        _items = new T[capacity];
        _keys = new T[0];
        _scratch = new T[0];
    }

    public CustomList(T[] collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        _items = new T[collection.Length];
        _keys = new T[0];
        _scratch = new T[0];
        for (var at = 0; at < collection.Length; at++) _items[at] = collection[at];

        _size = collection.Length;
    }

    public CustomList(IEnumerable<T> collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        _items = new T[0];
        _keys = new T[0];
        _scratch = new T[0];
        var walker = collection.GetEnumerator();
        try
        {
            if (CustomSequence<T>.Counts(walker))
            {
                _items = CustomSequence<T>.Drain(walker);
                _size = _items.Length;
                return;
            }

            while (walker.MoveNext())
            {
                var current = walker.Current;
                Add(current);
            }
        }
        finally
        {
            walker.Dispose();
        }
    }

    public int Capacity
    {
        get { return _items.Length; }
        set
        {
            if (value < _size)
                throw new ArgumentOutOfRangeException("value", "capacity was less than the current size.");

            if (value == _items.Length) return;

            var items = new T[value];
            for (var at = 0; at < _size; at++) items[at] = _items[at];
            _items = items;
        }
    }

    public int Count => _size;

    bool ICustomCollection<T>.IsReadOnly => false;

    internal int Version => _version;

    public T this[int index]
    {
        get
        {
            if (index < 0 || index >= _size)
                throw new ArgumentOutOfRangeException(
                    "index", "Index was out of range. Must be non-negative and less than the size of the collection.");

            return _items[index];
        }
        set
        {
            if (index < 0 || index >= _size)
                throw new ArgumentOutOfRangeException(
                    "index", "Index was out of range. Must be non-negative and less than the size of the collection.");

            _items[index] = value;
            _version++;
        }
    }

    internal T Zero()
    {
        return default!;
    }

    /// <summary>Adds the items one at a time to grow the capacity as the framework does.</summary>
    internal static CustomList<T> FromSequence(T[] items)
    {
        var list = new CustomList<T>();
        for (var at = 0; at < items.Length; at++) list.Add(items[at]);

        return list;
    }

    /// <summary>Copies a list into an array. A <c>null</c> list throws what the framework throws.</summary>
    internal static T[] Snapshot(CustomList<T> source, string name)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        return source.ToArray();
    }

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");

        if (_items.Length < capacity) Grow(capacity);

        return _items.Length;
    }

    public void Add(T item)
    {
        _version++;
        if (_size == _items.Length) Grow(_size + 1);

        _items[_size] = item;
        _size++;
    }

    public void AddRange(CustomList<T> collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        Place(_size, collection._items, collection._size);
    }

    public void AddRange(T[] collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        Place(_size, collection, collection.Length);
    }

    public void AddRange(IEnumerable<T> collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        var walker = collection.GetEnumerator();
        try
        {
            if (CustomSequence<T>.Counts(walker))
            {
                var items = CustomSequence<T>.Drain(walker);
                Place(_size, items, items.Length);
                return;
            }

            while (walker.MoveNext())
            {
                var current = walker.Current;
                Add(current);
            }
        }
        finally
        {
            walker.Dispose();
        }
    }

    /// <summary>Adds the elements one at a time as the framework does for a collection with no count.</summary>
    internal void AddSequence(T[] items)
    {
        for (var at = 0; at < items.Length; at++) Add(items[at]);
    }

    public void Insert(int index, T item)
    {
        if ((uint)index > (uint)_size)
            throw new ArgumentOutOfRangeException("index", "Index must be within the bounds of the List.");

        if (_size == _items.Length) Grow(_size + 1);

        for (var at = _size - 1; at >= index; at--) _items[at + 1] = _items[at];

        _items[index] = item;
        _size++;
        _version++;
    }

    public void InsertRange(int index, CustomList<T> collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        if ((uint)index > (uint)_size)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");

        Place(index, ReferenceEquals(collection, this) ? ToArray() : collection._items, collection._size);
    }

    public void InsertRange(int index, T[] collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        if ((uint)index > (uint)_size)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");

        Place(index, collection, collection.Length);
    }

    public void InsertRange(int index, IEnumerable<T> collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        if ((uint)index > (uint)_size)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");

        var walker = collection.GetEnumerator();
        try
        {
            if (CustomSequence<T>.Counts(walker))
            {
                var items = CustomSequence<T>.Drain(walker);
                Place(index, items, items.Length);
                return;
            }

            while (walker.MoveNext())
            {
                var current = walker.Current;
                Insert(index, current);
                index++;
            }
        }
        finally
        {
            walker.Dispose();
        }
    }

    /// <summary>Inserts the elements one at a time as the framework does for a collection with no count.</summary>
    internal void InsertSequence(int index, T[] items)
    {
        if ((uint)index > (uint)_size)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");

        for (var at = 0; at < items.Length; at++)
        {
            Insert(index, items[at]);
            index++;
        }
    }

    public bool Contains(T item)
    {
        return IndexOf(item) >= 0;
    }

    public int IndexOf(T item)
    {
        for (var at = 0; at < _size; at++)
            if (EqualityComparer<T>.Default.Equals(_items[at], item))
                return at;

        return -1;
    }

    public int LastIndexOf(T item)
    {
        for (var at = _size - 1; at >= 0; at--)
            if (EqualityComparer<T>.Default.Equals(_items[at], item))
                return at;

        return -1;
    }

    public bool Remove(T item)
    {
        var index = IndexOf(item);
        if (index < 0) return false;

        RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= _size)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than the size of the collection.");

        _size--;
        for (var at = index; at < _size; at++) _items[at] = _items[at + 1];

        _version++;
    }

    public void RemoveRange(int index, int count)
    {
        CheckRange(index, count);
        if (count == 0) return;

        _size -= count;
        for (var at = index; at < _size; at++) _items[at] = _items[at + count];

        _version++;
    }

    public void Clear()
    {
        _size = 0;
        _version++;
    }

    public void Reverse()
    {
        _scratch = new T[2];
        for (int low = 0, high = _size - 1; low < high; low++, high--) Swap(low, high);

        _version++;
    }

    public T[] ToArray()
    {
        var array = new T[_size];
        for (var at = 0; at < _size; at++) array[at] = _items[at];

        return array;
    }

    public CustomList<T> GetRange(int index, int count)
    {
        CheckRange(index, count);
        var list = new CustomList<T>(count);
        for (var at = 0; at < count; at++) list._items[at] = _items[index + at];

        list._size = count;
        return list;
    }

    public void CopyTo(T[] array)
    {
        CopyTo(array, 0);
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        CopyArray(_items, 0, array, arrayIndex, _size);
    }

    public void CopyTo(int index, T[] array, int arrayIndex, int count)
    {
        if (_size - index < count)
            throw new ArgumentException(BadRange);

        CopyArray(_items, index, array, arrayIndex, count);
    }

    public int BinarySearch(T item)
    {
        return SearchDefault(0, _size, item);
    }

    internal int SearchDefault(int index, int count, T item)
    {
        CheckRange(index, count);
        int found;
        try
        {
            found = DefaultSearch(index, count, item);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Failed to compare two elements in the array.", exception);
        }

        return found;
    }

    public int BinarySearch(T item, IComparer<T> comparer)
    {
        return BinarySearch(0, _size, item, comparer);
    }

    public int BinarySearch(int index, int count, T item, IComparer<T> comparer)
    {
        if (comparer is null) return SearchDefault(index, count, item);

        return SearchRange(index, count, item, Order(comparer));
    }

    internal int SearchWith(T item, Comparison<T> comparison)
    {
        return SearchRange(0, _size, item, comparison);
    }

    internal int SearchRange(int index, int count, T item, Comparison<T> comparison)
    {
        CheckRange(index, count);
        int found;
        try
        {
            found = OrderedSearch(index, count, item, comparison);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Failed to compare two elements in the array.", exception);
        }

        return found;
    }

    public void Sort()
    {
        SortDefault(0, _size, "");
    }

    public void Sort(Comparison<T> comparison)
    {
        if (comparison is null)
            throw new ArgumentNullException("comparison");

        SortRange(0, _size, comparison, ComparisonText());
    }

    public void Sort(IComparer<T> comparer)
    {
        Sort(0, _size, comparer);
    }

    public void Sort(int index, int count, IComparer<T> comparer)
    {
        if (comparer is null)
        {
            SortDefault(index, count, "");

            return;
        }

        SortRange(index, count, Order(comparer), NameOf(comparer));
    }

    internal void SortDefaultWith(string comparer)
    {
        SortDefault(0, _size, comparer);
    }

    internal void SortWith(Comparison<T> comparison, string comparer)
    {
        SortRange(0, _size, comparison, comparer);
    }

    internal void SortDefault(int index, int count, string comparer)
    {
        CheckRange(index, count);
        if (count > 1)
        {
            var depth = Load(index, count);
            try
            {
                IntroSort(0, count, 2 * (depth + 1));
            }
            catch (IndexOutOfRangeException)
            {
                Unload(index, count);
                throw new ArgumentException(Inconsistent(comparer));
            }
            catch (Exception exception)
            {
                Unload(index, count);
                throw new InvalidOperationException("Failed to compare two elements in the array.", exception);
            }

            Unload(index, count);
        }

        _version++;
    }

    internal void SortRange(int index, int count, Comparison<T> comparison, string comparer)
    {
        CheckRange(index, count);
        if (count > 1)
        {
            var depth = Load(index, count);
            try
            {
                OrderedIntroSort(comparison, 0, count, 2 * (depth + 1));
            }
            catch (IndexOutOfRangeException)
            {
                Unload(index, count);
                throw new ArgumentException(Inconsistent(comparer));
            }
            catch (Exception exception)
            {
                Unload(index, count);
                throw new InvalidOperationException("Failed to compare two elements in the array.", exception);
            }

            Unload(index, count);
        }

        _version++;
    }

    public T Find(Predicate<T> match)
    {
        var at = FindIndex(match);
        if (at >= 0) return _items[at];

        return Zero();
    }

    public int FindIndex(Predicate<T> match)
    {
        if (match is null)
            throw new ArgumentNullException("match");

        for (var at = 0; at < _size; at++)
        {
            var item = _items[at];
            if (match(item)) return at;
        }

        return -1;
    }

    public T FindLast(Predicate<T> match)
    {
        var at = FindLastIndex(match);
        if (at >= 0) return _items[at];

        return Zero();
    }

    public int FindLastIndex(Predicate<T> match)
    {
        if (match is null)
            throw new ArgumentNullException("match");

        for (var at = _size - 1; at >= 0; at--)
        {
            var item = _items[at];
            if (match(item)) return at;
        }

        return -1;
    }

    public CustomList<T> FindAll(Predicate<T> match)
    {
        if (match is null)
            throw new ArgumentNullException("match");

        var list = new CustomList<T>();
        for (var at = 0; at < _size; at++)
        {
            var item = _items[at];
            if (match(item)) list.Add(item);
        }

        return list;
    }

    public bool Exists(Predicate<T> match)
    {
        return FindIndex(match) >= 0;
    }

    public bool TrueForAll(Predicate<T> match)
    {
        if (match is null)
            throw new ArgumentNullException("match");

        for (var at = 0; at < _size; at++)
        {
            var item = _items[at];
            if (!match(item)) return false;
        }

        return true;
    }

    public int RemoveAll(Predicate<T> match)
    {
        if (match is null)
            throw new ArgumentNullException("match");

        var kept = 0;
        for (var at = 0; at < _size; at++)
        {
            var item = _items[at];
            if (match(item)) continue;

            _items[kept] = item;
            kept++;
        }

        var removed = _size - kept;
        if (removed == 0) return 0;

        _size = kept;
        _version++;

        return removed;
    }

    public void ForEach(Action<T> action)
    {
        if (action is null)
            throw new ArgumentNullException("action");

        var version = _version;
        for (var at = 0; at < _size; at++)
        {
            if (version != _version) break;

            var item = _items[at];
            action(item);
        }

        if (version != _version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
    }

    public void TrimExcess()
    {
        var threshold = (int)((long)_items.Length * 9 / 10);
        if (_size < threshold) Capacity = _size;
    }

    public CustomListEnumerator<T> GetEnumerator()
    {
        return new CustomListEnumerator<T>(this, _version, Zero());
    }

    int ICustomReadOnlyCollection<T>.Count => _size;

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomListWalker<T>(this, _version);
    }

    void ICustomReadOnlyList<T>.ItemInto(int index, ref T into)
    {
        var item = this[index];
        into = item;
    }

    // The clone reports the framework's name for the class of the comparer.
    private static string NameOf(IComparer<T> comparer)
    {
        return "";
    }

    private static Comparison<T> Order(IComparer<T> comparer)
    {
        return new Comparison<T>(new CustomComparerAdapter<T>(comparer).Compare);
    }

    private static string ComparisonText()
    {
        return "";
    }

    private static void CopyArray(T[] source, int sourceIndex, T[] destination, int destinationIndex, int length)
    {
        if (destination is null)
            throw new ArgumentNullException("destinationArray");

        if (length < 0)
            throw new ArgumentOutOfRangeException("length", length, "length ('" + length + "') must be a non-negative value.");

        if (sourceIndex < 0)
            throw new ArgumentOutOfRangeException(
                "sourceIndex", sourceIndex,
                "sourceIndex ('" + sourceIndex + "') must be greater than or equal to '0'.");

        if ((uint)(sourceIndex + length) > (uint)source.Length)
            throw new ArgumentException(
                "Source array was not long enough. Check the source index, length, and the array's lower bounds.",
                "sourceArray");

        if (destinationIndex < 0)
            throw new ArgumentOutOfRangeException(
                "destinationIndex", destinationIndex,
                "destinationIndex ('" + destinationIndex + "') must be greater than or equal to '0'.");

        if ((uint)(destinationIndex + length) > (uint)destination.Length)
            throw new ArgumentException(
                "Destination array was not long enough. Check the destination index, length, and the array's lower bounds.",
                "destinationArray");

        for (var at = 0; at < length; at++) destination[destinationIndex + at] = source[sourceIndex + at];
    }

    private void Grow(int capacity)
    {
        var grown = _items.Length == 0 ? 4 : 2 * _items.Length;
        if (grown < capacity) grown = capacity;

        Capacity = grown;
    }

    private void Place(int index, T[] source, int count)
    {
        if (count <= 0) return;

        if (_items.Length - _size < count) Grow(_size + count);

        for (var at = _size - 1; at >= index; at--) _items[at + count] = _items[at];

        for (var at = 0; at < count; at++) _items[index + at] = source[at];

        _size += count;
        _version++;
    }

    private void CheckRange(int index, int count)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException("index", "Non-negative number required.");

        if (count < 0)
            throw new ArgumentOutOfRangeException("count", "Non-negative number required.");

        if (_size - index < count)
            throw new ArgumentException(BadRange);
    }

    private static string Inconsistent(string comparer)
    {
        return "Unable to sort because the IComparer.Compare() method returns inconsistent results. "
               + "Either a value does not compare equal to itself, or one value repeatedly compared to another "
               + "value yields different results. IComparer: '" + comparer + "'.";
    }

    private int DefaultSearch(int index, int count, T item)
    {
        var low = index;
        var high = index + count - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            var order = DefaultOrder(_items[middle], item);
            if (order == 0) return middle;

            if (order < 0) low = middle + 1;
            else high = middle - 1;
        }

        return ~low;
    }

    private int OrderedSearch(int index, int count, T item, Comparison<T> comparison)
    {
        var low = index;
        var high = index + count - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            var order = comparison(_items[middle], item);
            if (order == 0) return middle;

            if (order < 0) low = middle + 1;
            else high = middle - 1;
        }

        return ~low;
    }

    private int Load(int index, int count)
    {
        _scratch = new T[2];
        _keys = new T[count];
        for (var at = 0; at < count; at++) _keys[at] = _items[index + at];

        var depth = 0;
        for (var length = (uint)count; length > 1; length >>= 1) depth++;

        return depth;
    }

    private void Unload(int index, int count)
    {
        for (var at = 0; at < count; at++) _items[index + at] = _keys[at];

        _keys = new T[0];
    }

    private void Swap(int left, int right)
    {
        _scratch[0] = _items[left];
        _items[left] = _items[right];
        _items[right] = _scratch[0];
    }

    private void SwapKeys(int left, int right)
    {
        _scratch[0] = _keys[left];
        _keys[left] = _keys[right];
        _keys[right] = _scratch[0];
    }

    internal static int DefaultOrder(T left, T right)
    {
        return Comparer<T>.Default.Compare(left, right);
    }

    private void SwapIfGreater(int left, int right)
    {
        if (DefaultOrder(_keys[left], _keys[right]) > 0) SwapKeys(left, right);
    }

    private void IntroSort(int low, int length, int depthLimit)
    {
        var partitionSize = length;
        while (partitionSize > 1)
        {
            if (partitionSize <= 16)
            {
                if (partitionSize == 2)
                {
                    SwapIfGreater(low, low + 1);
                    return;
                }

                if (partitionSize == 3)
                {
                    SwapIfGreater(low, low + 1);
                    SwapIfGreater(low, low + 2);
                    SwapIfGreater(low + 1, low + 2);
                    return;
                }

                InsertionSort(low, partitionSize);
                return;
            }

            if (depthLimit == 0)
            {
                HeapSort(low, partitionSize);
                return;
            }

            depthLimit--;
            var pivot = PickPivotAndPartition(low, partitionSize);
            IntroSort(low + pivot + 1, partitionSize - (pivot + 1), depthLimit);
            partitionSize = pivot;
        }
    }

    private int PickPivotAndPartition(int low, int length)
    {
        var high = length - 1;
        var middle = high >> 1;
        SwapIfGreater(low, low + middle);
        SwapIfGreater(low, low + high);
        SwapIfGreater(low + middle, low + high);

        _scratch[1] = _keys[low + middle];
        SwapKeys(low + middle, low + high - 1);

        var left = 0;
        var right = high - 1;
        while (left < right)
        {
            while (left < high - 1)
            {
                left++;
                if (!(DefaultOrder(_scratch[1], _keys[low + left]) > 0)) break;
            }

            while (right > 0)
            {
                right--;
                if (!(DefaultOrder(_scratch[1], _keys[low + right]) < 0)) break;
            }

            if (left >= right) break;

            SwapKeys(low + left, low + right);
        }

        if (left != high - 1) SwapKeys(low + left, low + high - 1);

        return left;
    }

    private void HeapSort(int low, int length)
    {
        for (var at = length >> 1; at >= 1; at--) DownHeap(low, at, length);

        for (var at = length; at > 1; at--)
        {
            SwapKeys(low, low + at - 1);
            DownHeap(low, 1, at - 1);
        }
    }

    private void DownHeap(int low, int index, int length)
    {
        _scratch[1] = _keys[low + index - 1];
        while (index <= length >> 1)
        {
            var child = 2 * index;
            if (child < length && DefaultOrder(_keys[low + child - 1], _keys[low + child]) < 0) child++;

            if (!(DefaultOrder(_scratch[1], _keys[low + child - 1]) < 0)) break;

            _keys[low + index - 1] = _keys[low + child - 1];
            index = child;
        }

        _keys[low + index - 1] = _scratch[1];
    }

    private void InsertionSort(int low, int length)
    {
        for (var at = 0; at < length - 1; at++)
        {
            _scratch[1] = _keys[low + at + 1];
            var back = at;
            while (back >= 0 && DefaultOrder(_scratch[1], _keys[low + back]) < 0)
            {
                _keys[low + back + 1] = _keys[low + back];
                back--;
            }

            _keys[low + back + 1] = _scratch[1];
        }
    }

    private T Read(int low, int length, int index)
    {
        if ((uint)index >= (uint)length)
            throw new IndexOutOfRangeException();

        return _keys[low + index];
    }

    private void OrderedSwapIfGreater(Comparison<T> comparison, int left, int right)
    {
        if (comparison(_keys[left], _keys[right]) > 0) SwapKeys(left, right);
    }

    private void OrderedIntroSort(Comparison<T> comparison, int low, int length, int depthLimit)
    {
        var partitionSize = length;
        while (partitionSize > 1)
        {
            if (partitionSize <= 16)
            {
                if (partitionSize == 2)
                {
                    OrderedSwapIfGreater(comparison, low, low + 1);
                    return;
                }

                if (partitionSize == 3)
                {
                    OrderedSwapIfGreater(comparison, low, low + 1);
                    OrderedSwapIfGreater(comparison, low, low + 2);
                    OrderedSwapIfGreater(comparison, low + 1, low + 2);
                    return;
                }

                OrderedInsertionSort(comparison, low, partitionSize);
                return;
            }

            if (depthLimit == 0)
            {
                OrderedHeapSort(comparison, low, partitionSize);
                return;
            }

            depthLimit--;
            var pivot = OrderedPartition(comparison, low, partitionSize);
            OrderedIntroSort(comparison, low + pivot + 1, partitionSize - (pivot + 1), depthLimit);
            partitionSize = pivot;
        }
    }

    private int OrderedPartition(Comparison<T> comparison, int low, int length)
    {
        var high = length - 1;
        var middle = high >> 1;
        OrderedSwapIfGreater(comparison, low, low + middle);
        OrderedSwapIfGreater(comparison, low, low + high);
        OrderedSwapIfGreater(comparison, low + middle, low + high);

        _scratch[1] = _keys[low + middle];
        SwapKeys(low + middle, low + high - 1);

        var left = 0;
        var right = high - 1;
        while (left < right)
        {
            do
            {
                left++;
            } while (comparison(Read(low, length, left), _scratch[1]) < 0);

            do
            {
                right--;
            } while (comparison(_scratch[1], Read(low, length, right)) < 0);

            if (left >= right) break;

            SwapKeys(low + left, low + right);
        }

        if (left != high - 1) SwapKeys(low + left, low + high - 1);

        return left;
    }

    private void OrderedHeapSort(Comparison<T> comparison, int low, int length)
    {
        for (var at = length >> 1; at >= 1; at--) OrderedDownHeap(comparison, low, at, length);

        for (var at = length; at > 1; at--)
        {
            SwapKeys(low, low + at - 1);
            OrderedDownHeap(comparison, low, 1, at - 1);
        }
    }

    private void OrderedDownHeap(Comparison<T> comparison, int low, int index, int length)
    {
        _scratch[1] = _keys[low + index - 1];
        while (index <= length >> 1)
        {
            var child = 2 * index;
            if (child < length && comparison(_keys[low + child - 1], _keys[low + child]) < 0) child++;

            if (!(comparison(_scratch[1], _keys[low + child - 1]) < 0)) break;

            _keys[low + index - 1] = _keys[low + child - 1];
            index = child;
        }

        _keys[low + index - 1] = _scratch[1];
    }

    private void OrderedInsertionSort(Comparison<T> comparison, int low, int length)
    {
        for (var at = 0; at < length - 1; at++)
        {
            _scratch[1] = _keys[low + at + 1];
            var back = at;
            while (back >= 0 && comparison(_scratch[1], _keys[low + back]) < 0)
            {
                _keys[low + back + 1] = _keys[low + back];
                back--;
            }

            _keys[low + back + 1] = _scratch[1];
        }
    }
}
