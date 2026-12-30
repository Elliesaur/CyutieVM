namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's hash set where an element is a struct the program declares.</summary>
internal sealed class CustomHashSet<T> : ICustomReadOnlySet<T>, ICustomCollection<T>
    where T : notnull
{
    private int[] _buckets;
    private int[] _hashes;
    private int[] _nexts;
    private T[] _items;
    private int _count;
    private int _freeList;
    private int _freeCount;
    private int _version;
    private IEqualityComparer<T>? _comparer;

    public CustomHashSet()
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
    }

    public CustomHashSet(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");

        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        if (capacity > 0) Initialize(capacity);
    }

    public CustomHashSet(T[] collection)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        if (collection is null)
            throw new ArgumentNullException("collection");

        if (collection.Length > 0) Initialize(collection.Length);

        AddArray(collection);
        if (_count > 0 && _items.Length / _count > 3) TrimExcess();
    }

    public CustomHashSet(CustomHashSet<T> collection)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        if (collection is null)
            throw new ArgumentNullException("collection");

        CopyFrom(collection);
    }

    public CustomHashSet(IEqualityComparer<T>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        Adopt(comparer);
    }

    public CustomHashSet(int capacity, IEqualityComparer<T>? comparer)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");

        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        Adopt(comparer);
        if (capacity > 0) Initialize(capacity);
    }

    public CustomHashSet(T[] collection, IEqualityComparer<T>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        Adopt(comparer);
        if (collection is null)
            throw new ArgumentNullException("collection");

        if (collection.Length > 0) Initialize(collection.Length);

        AddArray(collection);
        if (_count > 0 && _items.Length / _count > 3) TrimExcess();
    }

    public CustomHashSet(CustomHashSet<T> collection, IEqualityComparer<T>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        Adopt(comparer);
        if (collection is null)
            throw new ArgumentNullException("collection");

        if (ReferenceEquals(collection._comparer, _comparer))
        {
            CopyFrom(collection);
            return;
        }

        if (collection.Count > 0) Initialize(collection.Count);

        AddSet(collection);
        if (_count > 0 && _items.Length / _count > 3) TrimExcess();
    }

    public CustomHashSet(IEnumerable<T> collection)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        Construct(collection);
    }

    public CustomHashSet(IEnumerable<T> collection, IEqualityComparer<T>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _items = new T[0];
        _freeList = -1;
        Adopt(comparer);
        Construct(collection);
    }

    public int Count => _count - _freeCount;

    bool ICustomCollection<T>.IsReadOnly => false;

    public IEqualityComparer<T> Comparer
    {
        get
        {
            if (_comparer is null) return Standard();

            return _comparer;
        }
    }

    internal int Version => _version;

    internal int Used => _count;

    internal bool IsUsed(int index)
    {
        return _nexts[index] >= -1;
    }

    internal T ItemAt(int index)
    {
        return _items[index];
    }

    internal T Zero()
    {
        return default!;
    }

    /// <summary>Adds the items one at a time without sizing the set from their count.</summary>
    internal static CustomHashSet<T> FromSequence(T[] items)
    {
        var set = new CustomHashSet<T>();
        set.AddArray(items);
        if (set._count > 0 && set._items.Length / set._count > 3) set.TrimExcess();

        return set;
    }

    internal static CustomHashSet<T> FromSequence(T[] items, IEqualityComparer<T>? comparer)
    {
        var set = new CustomHashSet<T>();
        set.Adopt(comparer);
        set.AddArray(items);
        if (set._count > 0 && set._items.Length / set._count > 3) set.TrimExcess();

        return set;
    }

    /// <summary>
    ///     Copies a set into an array in enumeration order. A <c>null</c> set throws what the framework throws.
    /// </summary>
    internal static T[] Snapshot(CustomHashSet<T> source, string name)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        var items = new T[source.Count];
        var kept = 0;
        for (var at = 0; at < source._count; at++)
        {
            if (!source.IsUsed(at)) continue;

            items[kept] = source._items[at];
            kept++;
        }

        return items;
    }

    public bool Add(T item)
    {
        int location;
        return Insert(item, out location);
    }

    void ICustomCollection<T>.Add(T item)
    {
        Add(item);
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        if (array is null)
            throw new ArgumentNullException("array");

        if (arrayIndex < 0)
            throw new ArgumentOutOfRangeException("arrayIndex", "Non-negative number required.");

        if (arrayIndex > array.Length || Count > array.Length - arrayIndex)
            throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");

        for (var at = 0; at < _count; at++)
        {
            if (!IsUsed(at)) continue;

            array[arrayIndex] = _items[at];
            arrayIndex++;
        }
    }

    public bool Contains(T item)
    {
        return Find(item) >= 0;
    }

    public bool Remove(T item)
    {
        if (_buckets.Length == 0) return false;

        var hash = HashOf(item);
        var bucket = hash % _buckets.Length;
        var last = -1;
        for (var index = _buckets[bucket] - 1; index >= 0; last = index, index = _nexts[index])
        {
            if (_hashes[index] != hash || !Same(_items[index], item)) continue;

            if (last < 0) _buckets[bucket] = _nexts[index] + 1;
            else _nexts[last] = _nexts[index];

            _nexts[index] = -3 - _freeList;
            _freeList = index;
            _freeCount++;
            return true;
        }

        return false;
    }

    public void Clear()
    {
        if (_count == 0) return;

        for (var at = 0; at < _buckets.Length; at++) _buckets[at] = 0;

        _count = 0;
        _freeList = -1;
        _freeCount = 0;
    }

    public void UnionWith(T[] other)
    {
        AddArray(other);
    }

    public void UnionWith(IEnumerable<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        var walker = other.GetEnumerator();
        try
        {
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

    public void UnionWith(CustomHashSet<T> other)
    {
        AddSet(other);
    }

    public void IntersectWith(T[] other)
    {
        Intersect(other, true);
    }

    /// <summary>
    ///     Intersects with a sequence that has no known count. An empty one removes each element in turn.
    /// </summary>
    internal void IntersectWithSequence(T[] other)
    {
        Intersect(other, false);
    }

    public void IntersectWith(IEnumerable<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return;

        bool counted;
        var items = CustomSequence<T>.Gather(other, "other", out counted);
        if (counted)
            IntersectWith(items);
        else
            IntersectWithSequence(items);
    }

    public void IntersectWith(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other))
        {
            IntersectWith(Snapshot(other, "other"));
            return;
        }

        if (Count == 0 || ReferenceEquals(other, this)) return;

        if (other.Count == 0)
        {
            Clear();
            return;
        }

        for (var at = 0; at < _count; at++)
        {
            if (!IsUsed(at)) continue;

            var item = _items[at];
            if (!other.Contains(item)) Remove(item);
        }
    }

    public void ExceptWith(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return;

        for (var at = 0; at < other.Length; at++) Remove(other[at]);
    }

    public void ExceptWith(IEnumerable<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return;

        if (ReferenceEquals(other, this))
        {
            Clear();
            return;
        }

        var walker = other.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var current = walker.Current;
                Remove(current);
            }
        }
        finally
        {
            walker.Dispose();
        }
    }

    public void ExceptWith(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return;

        if (ReferenceEquals(other, this))
        {
            Clear();
            return;
        }

        for (var at = 0; at < other._count; at++)
            if (other.IsUsed(at))
                Remove(other._items[at]);
    }

    public void SymmetricExceptWith(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0)
        {
            AddArray(other);
            return;
        }

        var original = _count;
        var removals = new bool[original];
        var additions = new bool[original];
        for (var at = 0; at < other.Length; at++)
        {
            int location;
            if (Insert(other[at], out location))
            {
                if (location < original) additions[location] = true;
            }
            else if (location < original && !additions[location])
            {
                removals[location] = true;
            }
        }

        for (var at = 0; at < original; at++)
            if (removals[at])
                Remove(_items[at]);
    }

    public void SymmetricExceptWith(IEnumerable<T> other)
    {
        if (ReferenceEquals(other, this))
        {
            Clear();
            return;
        }

        if (other is CustomHashSet<T> set)
        {
            SymmetricExceptWith(set);
            return;
        }

        SymmetricExceptWith(CustomSequence<T>.Gather(other, "other"));
    }

    public void SymmetricExceptWith(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other))
        {
            SymmetricExceptWith(Snapshot(other, "other"));
            return;
        }

        if (Count == 0)
        {
            AddSet(other);
            return;
        }

        if (ReferenceEquals(other, this))
        {
            Clear();
            return;
        }

        for (var at = 0; at < other._count; at++)
        {
            if (!other.IsUsed(at)) continue;

            var item = other._items[at];
            if (!Remove(item)) Add(item);
        }
    }

    public bool IsSubsetOf(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return true;

        if (Count > other.Length) return false;

        int unique;
        int unfound;
        CountMatches(other, false, out unique, out unfound);
        return unique == Count && unfound >= 0;
    }

    public bool IsSubsetOf(IEnumerable<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return true;

        return IsSubsetOf(CustomSequence<T>.Gather(other, "other"));
    }

    public bool IsSubsetOf(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other)) return IsSubsetOf(Snapshot(other, "other"));

        if (Count == 0 || ReferenceEquals(other, this)) return true;

        if (Count > other.Count) return false;

        return ContainedIn(other);
    }

    public bool IsProperSubsetOf(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (other.Length <= Count) return false;

        if (Count == 0) return true;

        int unique;
        int unfound;
        CountMatches(other, false, out unique, out unfound);
        return unique == Count && unfound > 0;
    }

    public bool IsProperSubsetOf(IEnumerable<T> other)
    {
        return IsProperSubsetOf(CustomSequence<T>.Gather(other, "other"));
    }

    public bool IsProperSubsetOf(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other)) return IsProperSubsetOf(Snapshot(other, "other"));

        if (ReferenceEquals(other, this)) return false;

        if (other.Count <= Count) return false;

        if (Count == 0) return true;

        return ContainedIn(other);
    }

    public bool IsSupersetOf(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (other.Length == 0) return true;

        for (var at = 0; at < other.Length; at++)
            if (!Contains(other[at]))
                return false;

        return true;
    }

    public bool IsSupersetOf(IEnumerable<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        var walker = other.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var current = walker.Current;
                if (!Contains(current)) return false;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return true;
    }

    public bool IsSupersetOf(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other)) return IsSupersetOf(Snapshot(other, "other"));

        if (ReferenceEquals(other, this)) return true;

        if (other.Count == 0) return true;

        if (other.Count > Count) return false;

        for (var at = 0; at < other._count; at++)
            if (other.IsUsed(at) && !Contains(other._items[at]))
                return false;

        return true;
    }

    public bool IsProperSupersetOf(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return false;

        if (other.Length == 0) return true;

        int unique;
        int unfound;
        CountMatches(other, true, out unique, out unfound);
        return unique < Count && unfound == 0;
    }

    public bool IsProperSupersetOf(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other)) return IsProperSupersetOf(Snapshot(other, "other"));

        if (Count == 0 || ReferenceEquals(other, this)) return false;

        if (other.Count == 0) return true;

        if (other.Count >= Count) return false;

        return other.ContainedIn(this);
    }

    public bool Overlaps(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return false;

        for (var at = 0; at < other.Length; at++)
            if (Contains(other[at]))
                return true;

        return false;
    }

    public bool Overlaps(IEnumerable<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return false;

        var walker = other.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var current = walker.Current;
                if (Contains(current)) return true;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return false;
    }

    public bool Overlaps(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return false;

        if (ReferenceEquals(other, this)) return true;

        for (var at = 0; at < other._count; at++)
            if (other.IsUsed(at) && Contains(other._items[at]))
                return true;

        return false;
    }

    public bool SetEquals(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return other.Length == 0;

        if (Count > other.Length) return false;

        int unique;
        int unfound;
        CountMatches(other, true, out unique, out unfound);
        return unique == Count && unfound == 0;
    }

    public bool SetEquals(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (!SameComparer(other)) return SetEquals(Snapshot(other, "other"));

        if (ReferenceEquals(other, this)) return true;

        if (Count == 0) return other.Count == 0;

        if (Count != other.Count) return false;

        return ContainedIn(other);
    }

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");

        var current = _items.Length;
        if (current >= capacity) return current;

        if (_buckets.Length == 0)
        {
            Initialize(capacity);
            return _items.Length;
        }

        var size = CustomPrimes.GetPrime(capacity);
        Resize(size);
        return size;
    }

    public void TrimExcess()
    {
        TrimExcess(Count);
    }

    public void TrimExcess(int capacity)
    {
        if (capacity < Count)
            throw new ArgumentOutOfRangeException(
                "capacity", capacity, "capacity ('" + capacity + "') must be greater than or equal to '" + Count + "'.");

        var size = CustomPrimes.GetPrime(capacity);
        if (size >= _items.Length) return;

        var count = _count;
        var hashes = _hashes;
        var nexts = _nexts;
        var items = _items;
        _version++;
        Initialize(size);
        var kept = 0;
        for (var at = 0; at < count; at++)
        {
            if (nexts[at] < -1) continue;

            var bucket = hashes[at] % _buckets.Length;
            _hashes[kept] = hashes[at];
            _items[kept] = items[at];
            _nexts[kept] = _buckets[bucket] - 1;
            _buckets[bucket] = kept + 1;
            kept++;
        }

        _count = kept;
        _freeCount = 0;
    }

    public CustomHashSetEnumerator<T> GetEnumerator()
    {
        return new CustomHashSetEnumerator<T>(this, _version, Zero());
    }

    int ICustomReadOnlyCollection<T>.Count => Count;

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomHashSetWalker<T>(this, _version);
    }

    private void Construct(IEnumerable<T> collection)
    {
        if (collection is CustomHashSet<T> set && SameComparer(set))
        {
            CopyFrom(set);
            return;
        }

        bool counted;
        var items = CustomSequence<T>.Gather(collection, "collection", out counted);
        if (counted && items.Length > 0) Initialize(items.Length);

        AddArray(items);
        if (_count > 0 && _items.Length / _count > 3) TrimExcess();
    }

    private void Initialize(int capacity)
    {
        var size = CustomPrimes.GetPrime(capacity);
        _freeList = -1;
        _buckets = new int[size];
        _hashes = new int[size];
        _nexts = new int[size];
        _items = new T[size];
    }

    private static IEqualityComparer<T> Standard()
    {
        return null!;
    }

    private void Adopt(IEqualityComparer<T>? comparer)
    {
        if (comparer is not null && !ReferenceEquals(comparer, Standard())) _comparer = comparer;
    }

    private bool SameComparer(CustomHashSet<T> other)
    {
        return ReferenceEquals(_comparer, other._comparer);
    }

    private void CopyFrom(CustomHashSet<T> collection)
    {
        if (collection.Count == 0) return;

        var capacity = collection._buckets.Length;
        var threshold = CustomPrimes.ExpandPrime(collection.Count + 1);
        if (threshold >= capacity)
        {
            _buckets = new int[capacity];
            _hashes = new int[capacity];
            _nexts = new int[capacity];
            _items = new T[capacity];
            for (var at = 0; at < capacity; at++)
            {
                _buckets[at] = collection._buckets[at];
                _hashes[at] = collection._hashes[at];
                _nexts[at] = collection._nexts[at];
                _items[at] = collection._items[at];
            }

            _freeList = collection._freeList;
            _freeCount = collection._freeCount;
            _count = collection._count;
            return;
        }

        Initialize(collection.Count);
        for (var at = 0; at < collection._count; at++)
            if (collection.IsUsed(at))
                Add(collection._items[at]);
    }

    private int HashOf(T item)
    {
        if (_comparer is null) return DefaultHash(item);

        return CustomHash(item);
    }

    private bool Same(T left, T right)
    {
        if (_comparer is null) return DefaultSame(left, right);

        return CustomSame(left, right);
    }

    private static int DefaultHash(T item)
    {
        return EqualityComparer<T>.Default.GetHashCode(item) & 0x7FFFFFFF;
    }

    private static bool DefaultSame(T left, T right)
    {
        return EqualityComparer<T>.Default.Equals(left, right);
    }

    private int CustomHash(T item)
    {
        return _comparer!.GetHashCode(item) & 0x7FFFFFFF;
    }

    private bool CustomSame(T left, T right)
    {
        return _comparer!.Equals(left, right);
    }

    private int Find(T item)
    {
        if (_buckets.Length == 0) return -1;

        var hash = HashOf(item);
        for (var index = _buckets[hash % _buckets.Length] - 1; index >= 0; index = _nexts[index])
            if (_hashes[index] == hash && Same(_items[index], item))
                return index;

        return -1;
    }

    private bool Insert(T item, out int location)
    {
        if (_buckets.Length == 0) Initialize(0);

        var hash = HashOf(item);
        var bucket = hash % _buckets.Length;
        for (var index = _buckets[bucket] - 1; index >= 0; index = _nexts[index])
        {
            if (_hashes[index] != hash || !Same(_items[index], item)) continue;

            location = index;
            return false;
        }

        int slot;
        if (_freeCount > 0)
        {
            slot = _freeList;
            _freeList = -3 - _nexts[slot];
            _freeCount--;
        }
        else
        {
            if (_count == _items.Length)
            {
                Resize(CustomPrimes.ExpandPrime(_count));
                bucket = hash % _buckets.Length;
            }

            slot = _count;
            _count++;
        }

        _hashes[slot] = hash;
        _nexts[slot] = _buckets[bucket] - 1;
        _items[slot] = item;
        _buckets[bucket] = slot + 1;
        _version++;
        location = slot;
        return true;
    }

    private void Resize(int size)
    {
        var buckets = new int[size];
        var hashes = new int[size];
        var nexts = new int[size];
        var items = new T[size];
        for (var at = 0; at < _count; at++)
        {
            hashes[at] = _hashes[at];
            nexts[at] = _nexts[at];
            items[at] = _items[at];
        }

        for (var at = 0; at < _count; at++)
        {
            if (nexts[at] < -1) continue;

            var bucket = hashes[at] % size;
            nexts[at] = buckets[bucket] - 1;
            buckets[bucket] = at + 1;
        }

        _buckets = buckets;
        _hashes = hashes;
        _nexts = nexts;
        _items = items;
    }

    private void AddArray(T[] other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        for (var at = 0; at < other.Length; at++) Add(other[at]);
    }

    private void AddSet(CustomHashSet<T> other)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        for (var at = 0; at < other._count; at++)
            if (other.IsUsed(at))
                Add(other._items[at]);
    }

    private bool ContainedIn(CustomHashSet<T> other)
    {
        for (var at = 0; at < _count; at++)
            if (IsUsed(at) && !other.Contains(_items[at]))
                return false;

        return true;
    }

    private void Intersect(T[] other, bool countable)
    {
        if (other is null)
            throw new ArgumentNullException("other");

        if (Count == 0) return;

        if (countable && other.Length == 0)
        {
            Clear();
            return;
        }

        var original = _count;
        var marks = new bool[original];
        for (var at = 0; at < other.Length; at++)
        {
            var index = Find(other[at]);
            if (index >= 0) marks[index] = true;
        }

        for (var at = 0; at < original; at++)
            if (IsUsed(at) && !marks[at])
                Remove(_items[at]);
    }

    private void CountMatches(T[] other, bool stopAtUnfound, out int unique, out int unfound)
    {
        unique = 0;
        unfound = 0;
        var marks = new bool[_count];
        for (var at = 0; at < other.Length; at++)
        {
            var index = Find(other[at]);
            if (index >= 0)
            {
                if (marks[index]) continue;

                marks[index] = true;
                unique++;
            }
            else
            {
                unfound++;
                if (stopAtUnfound) return;
            }
        }
    }
}
