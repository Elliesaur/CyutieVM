namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's dictionary where a key or a value is a struct the program declares.</summary>
internal sealed class CustomDictionary<TKey, TValue>
    : ICustomReadOnlyDictionary<TKey, TValue>, ICustomDictionary<TKey, TValue>
    where TKey : notnull
{
    private int[] _buckets;
    private int[] _hashes;
    private int[] _nexts;
    private TKey[] _keys;
    private TValue[] _values;
    private int _count;
    private int _freeList;
    private int _freeCount;
    private int _version;
    private IEqualityComparer<TKey>? _comparer;
    private CustomKeys<TKey, TValue>? _keysView;
    private CustomValues<TKey, TValue>? _valuesView;

    public CustomDictionary()
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
    }

    public CustomDictionary(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");

        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        if (capacity > 0) Initialize(capacity);
    }

    public CustomDictionary(CustomDictionary<TKey, TValue> dictionary)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        if (dictionary is null)
            throw new ArgumentNullException("dictionary");

        if (dictionary.Count > 0) Initialize(dictionary.Count);

        for (var at = 0; at < dictionary._count; at++)
            if (dictionary.IsUsed(at))
                Add(dictionary._keys[at], dictionary._values[at]);
    }

    public CustomDictionary(CustomKeyValuePair<TKey, TValue>[] collection)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        if (collection is null)
            throw new ArgumentNullException("collection");

        if (collection.Length > 0) Initialize(collection.Length);

        for (var at = 0; at < collection.Length; at++)
            Add(collection[at].Key, collection[at].Value);
    }

    public CustomDictionary(ICustomEnumerable<CustomKeyValuePair<TKey, TValue>> collection)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        AddEach(collection);
    }

    public CustomDictionary(IEqualityComparer<TKey>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        Adopt(comparer);
    }

    public CustomDictionary(int capacity, IEqualityComparer<TKey>? comparer)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");

        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        if (capacity > 0) Initialize(capacity);

        Adopt(comparer);
    }

    public CustomDictionary(CustomDictionary<TKey, TValue> dictionary, IEqualityComparer<TKey>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        if (dictionary is not null && dictionary.Count > 0) Initialize(dictionary.Count);

        Adopt(comparer);
        if (dictionary is null)
            throw new ArgumentNullException("dictionary");

        var alike = ReferenceEquals(dictionary._comparer, _comparer);
        var kept = 0;
        for (var at = 0; at < dictionary._count; at++)
        {
            if (!dictionary.IsUsed(at)) continue;

            if (!alike)
            {
                Add(dictionary._keys[at], dictionary._values[at]);
                continue;
            }

            var bucket = dictionary._hashes[at] % _buckets.Length;
            _hashes[kept] = dictionary._hashes[at];
            _keys[kept] = dictionary._keys[at];
            _values[kept] = dictionary._values[at];
            _nexts[kept] = _buckets[bucket] - 1;
            _buckets[bucket] = kept + 1;
            kept++;
        }

        if (alike)
        {
            _count = kept;
            _freeCount = 0;
        }
    }

    public CustomDictionary(
        ICustomEnumerable<CustomKeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        Adopt(comparer);
        AddEach(collection);
    }

    public CustomDictionary(CustomKeyValuePair<TKey, TValue>[] collection, IEqualityComparer<TKey>? comparer)
    {
        _buckets = new int[0];
        _hashes = new int[0];
        _nexts = new int[0];
        _keys = new TKey[0];
        _values = new TValue[0];
        _freeList = -1;
        if (collection is not null && collection.Length > 0) Initialize(collection.Length);

        Adopt(comparer);
        if (collection is null)
            throw new ArgumentNullException("collection");

        for (var at = 0; at < collection.Length; at++)
            Add(collection[at].Key, collection[at].Value);
    }

    public int Count => _count - _freeCount;

    internal int Version => _version;

    internal int Used => _count;

    public TValue this[TKey key]
    {
        get
        {
            var index = Find(key);
            if (index < 0)
                throw new KeyNotFoundException("The given key '" + KeyText(key) + "' was not present in the dictionary.");

            return _values[index];
        }
        set { Insert(key, value, false); }
    }

    public IEqualityComparer<TKey> Comparer
    {
        get
        {
            if (_comparer is null) return Standard();

            return _comparer;
        }
    }

    public CustomKeys<TKey, TValue> Keys
    {
        get
        {
            if (_keysView is null) _keysView = new CustomKeys<TKey, TValue>(this);

            return _keysView;
        }
    }

    public CustomValues<TKey, TValue> Values
    {
        get
        {
            if (_valuesView is null) _valuesView = new CustomValues<TKey, TValue>(this);

            return _valuesView;
        }
    }

    ICustomEnumerable<TKey> ICustomReadOnlyDictionary<TKey, TValue>.Keys => Keys;

    ICustomEnumerable<TValue> ICustomReadOnlyDictionary<TKey, TValue>.Values => Values;

    ICustomCollection<TKey> ICustomDictionary<TKey, TValue>.Keys => Keys;

    ICustomCollection<TValue> ICustomDictionary<TKey, TValue>.Values => Values;

    bool ICustomCollection<CustomKeyValuePair<TKey, TValue>>.IsReadOnly => false;

    internal bool IsUsed(int index)
    {
        return _nexts[index] >= -1;
    }

    internal TKey KeyAt(int index)
    {
        return _keys[index];
    }

    internal TValue ValueAt(int index)
    {
        return _values[index];
    }

    internal TKey ZeroKey()
    {
        return default!;
    }

    internal TValue ZeroValue()
    {
        return default!;
    }

    public void Add(TKey key, TValue value)
    {
        Insert(key, value, true);
    }

    public bool TryAdd(TKey key, TValue value)
    {
        return Insert(key, value, false, true);
    }

    public bool ContainsKey(TKey key)
    {
        return Find(key) >= 0;
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        var index = Find(key);
        if (index >= 0)
        {
            value = _values[index];
            return true;
        }

        value = default!;
        return false;
    }

    public bool Remove(TKey key, out TValue value)
    {
        var index = Find(key);
        if (index < 0)
        {
            value = default!;
            return false;
        }

        value = _values[index];
        return Remove(key);
    }

    public bool Remove(TKey key)
    {
        CheckKey(key);
        if (_buckets.Length == 0) return false;

        var hash = HashOf(key);
        var bucket = hash % _buckets.Length;
        var last = -1;
        for (var index = _buckets[bucket] - 1; index >= 0; last = index, index = _nexts[index])
        {
            if (_hashes[index] != hash || !Same(_keys[index], key)) continue;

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

    public bool ContainsValue(TValue value)
    {
        for (var at = 0; at < _count; at++)
            if (_nexts[at] >= -1 && EqualityComparer<TValue>.Default.Equals(_values[at], value))
                return true;

        return false;
    }

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");

        var current = _keys.Length;
        if (current >= capacity) return current;

        _version++;
        if (_buckets.Length == 0)
        {
            Initialize(capacity);
            return _keys.Length;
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
            throw new ArgumentOutOfRangeException("capacity");

        var size = CustomPrimes.GetPrime(capacity);
        if (size >= _keys.Length) return;

        var count = _count;
        var hashes = _hashes;
        var nexts = _nexts;
        var keys = _keys;
        var values = _values;
        _version++;
        Initialize(size);
        var kept = 0;
        for (var at = 0; at < count; at++)
        {
            if (nexts[at] < -1) continue;

            var bucket = hashes[at] % _buckets.Length;
            _hashes[kept] = hashes[at];
            _keys[kept] = keys[at];
            _values[kept] = values[at];
            _nexts[kept] = _buckets[bucket] - 1;
            _buckets[bucket] = kept + 1;
            kept++;
        }

        _count = kept;
        _freeCount = 0;
    }

    public CustomDictionaryEnumerator<TKey, TValue> GetEnumerator()
    {
        return new CustomDictionaryEnumerator<TKey, TValue>(this, _version, new CustomKeyValuePair<TKey, TValue>(ZeroKey(), ZeroValue()));
    }

    int ICustomReadOnlyCollection<CustomKeyValuePair<TKey, TValue>>.Count => Count;

    void ICustomCollection<CustomKeyValuePair<TKey, TValue>>.Add(CustomKeyValuePair<TKey, TValue> item)
    {
        Add(item.Key, item.Value);
    }

    bool ICustomCollection<CustomKeyValuePair<TKey, TValue>>.Contains(CustomKeyValuePair<TKey, TValue> item)
    {
        return TryGetValue(item.Key, out var held) && EqualityComparer<TValue>.Default.Equals(held, item.Value);
    }

    bool ICustomCollection<CustomKeyValuePair<TKey, TValue>>.Remove(CustomKeyValuePair<TKey, TValue> item)
    {
        return TryGetValue(item.Key, out var held) && EqualityComparer<TValue>.Default.Equals(held, item.Value)
                                                   && Remove(item.Key);
    }

    void ICustomCollection<CustomKeyValuePair<TKey, TValue>>.CopyTo(CustomKeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        if (array is null)
            throw new ArgumentNullException("array");

        if ((uint)arrayIndex > (uint)array.Length)
            throw new ArgumentOutOfRangeException("index", "Non-negative number required.");

        if (array.Length - arrayIndex < Count)
            throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");

        for (var at = 0; at < _count; at++)
        {
            if (!IsUsed(at)) continue;

            array[arrayIndex] = new CustomKeyValuePair<TKey, TValue>(_keys[at], _values[at]);
            arrayIndex++;
        }
    }

    ICustomEnumerator<CustomKeyValuePair<TKey, TValue>> ICustomEnumerable<CustomKeyValuePair<TKey, TValue>>.GetEnumerator()
    {
        return new CustomDictionaryWalker<TKey, TValue>(this, _version);
    }

    private void Initialize(int capacity)
    {
        var size = CustomPrimes.GetPrime(capacity);
        _freeList = -1;
        _buckets = new int[size];
        _hashes = new int[size];
        _nexts = new int[size];
        _keys = new TKey[size];
        _values = new TValue[size];
    }

    private void AddEach(ICustomEnumerable<CustomKeyValuePair<TKey, TValue>> collection)
    {
        if (collection is null)
            throw new ArgumentNullException("collection");

        var walker = collection.GetEnumerator();
        try
        {
            while (walker.MoveNext()) Add(walker.Current.Key, walker.Current.Value);
        }
        finally
        {
            walker.Dispose();
        }
    }

    private static string KeyText(TKey key)
    {
        return key.ToString()!;
    }

    private static void CheckKey(TKey key)
    {
        if (key is null) throw new ArgumentNullException("key");
    }

    private static IEqualityComparer<TKey> Standard()
    {
        return null!;
    }

    private void Adopt(IEqualityComparer<TKey>? comparer)
    {
        if (comparer is not null && !ReferenceEquals(comparer, Standard())) _comparer = comparer;
    }

    private int HashOf(TKey key)
    {
        if (_comparer is null) return DefaultHash(key);

        return CustomHash(key);
    }

    private bool Same(TKey left, TKey right)
    {
        if (_comparer is null) return DefaultSame(left, right);

        return CustomSame(left, right);
    }

    private static int DefaultHash(TKey key)
    {
        return EqualityComparer<TKey>.Default.GetHashCode(key) & 0x7FFFFFFF;
    }

    private static bool DefaultSame(TKey left, TKey right)
    {
        return EqualityComparer<TKey>.Default.Equals(left, right);
    }

    private int CustomHash(TKey key)
    {
        return _comparer!.GetHashCode(key) & 0x7FFFFFFF;
    }

    private bool CustomSame(TKey left, TKey right)
    {
        return _comparer!.Equals(left, right);
    }

    private int Find(TKey key)
    {
        CheckKey(key);
        if (_buckets.Length == 0) return -1;

        var hash = HashOf(key);
        for (var index = _buckets[hash % _buckets.Length] - 1; index >= 0; index = _nexts[index])
            if (_hashes[index] == hash && Same(_keys[index], key))
                return index;

        return -1;
    }

    private bool Insert(TKey key, TValue value, bool throwOnExisting, bool onlyIfAbsent = false)
    {
        CheckKey(key);
        if (_buckets.Length == 0) Initialize(0);

        var hash = HashOf(key);
        var bucket = hash % _buckets.Length;
        for (var index = _buckets[bucket] - 1; index >= 0; index = _nexts[index])
        {
            if (_hashes[index] != hash || !Same(_keys[index], key)) continue;

            if (throwOnExisting)
                throw new ArgumentException("An item with the same key has already been added. Key: " + KeyText(key));

            if (onlyIfAbsent) return false;

            _values[index] = value;
            return true;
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
            if (_count == _keys.Length)
            {
                Resize(CustomPrimes.ExpandPrime(_count));
                bucket = hash % _buckets.Length;
            }

            slot = _count;
            _count++;
        }

        _hashes[slot] = hash;
        _nexts[slot] = _buckets[bucket] - 1;
        _keys[slot] = key;
        _values[slot] = value;
        _buckets[bucket] = slot + 1;
        _version++;
        return true;
    }

    private void Resize(int size)
    {
        var buckets = new int[size];
        var hashes = new int[size];
        var nexts = new int[size];
        var keys = new TKey[size];
        var values = new TValue[size];
        for (var at = 0; at < _count; at++)
        {
            hashes[at] = _hashes[at];
            nexts[at] = _nexts[at];
            keys[at] = _keys[at];
            values[at] = _values[at];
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
        _keys = keys;
        _values = values;
    }
}
