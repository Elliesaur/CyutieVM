namespace CyutieVM.Core.Front.Collections;

/// <summary>Adapts a host dictionary to an owned dictionary.</summary>
internal sealed class CustomInterfaceDictionary<TKey, TValue>
    : ICustomDictionary<TKey, TValue>, ICustomReadOnlyDictionary<TKey, TValue>
{
    private readonly IDictionary<TKey, TValue> _source;

    internal CustomInterfaceDictionary(IDictionary<TKey, TValue> source)
    {
        _source = source;
    }

    internal static CustomInterfaceDictionary<TKey, TValue>? Of(IDictionary<TKey, TValue>? source)
    {
        return source is null ? null : new CustomInterfaceDictionary<TKey, TValue>(source);
    }

    public TValue this[TKey key]
    {
        get => _source[key];
        set => _source[key] = value;
    }

    public ICustomCollection<TKey> Keys => new CustomInterfaceCollection<TKey>(_source.Keys);

    public ICustomCollection<TValue> Values => new CustomInterfaceCollection<TValue>(_source.Values);

    ICustomEnumerable<TKey> ICustomReadOnlyDictionary<TKey, TValue>.Keys => Keys;

    ICustomEnumerable<TValue> ICustomReadOnlyDictionary<TKey, TValue>.Values => Values;

    public int Count => _source.Count;

    public bool IsReadOnly => _source.IsReadOnly;

    public void Add(TKey key, TValue value)
    {
        _source.Add(key, value);
    }

    public bool ContainsKey(TKey key)
    {
        return _source.ContainsKey(key);
    }

    public bool Remove(TKey key)
    {
        return _source.Remove(key);
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        return _source.TryGetValue(key, out value!);
    }

    public void Add(CustomKeyValuePair<TKey, TValue> item)
    {
        _source.Add(new KeyValuePair<TKey, TValue>(item.Key, item.Value));
    }

    public void Clear()
    {
        _source.Clear();
    }

    public bool Contains(CustomKeyValuePair<TKey, TValue> item)
    {
        return _source.Contains(new KeyValuePair<TKey, TValue>(item.Key, item.Value));
    }

    // The host cannot write the engine's array and the pairs are copied one by one with the framework's checks.
    public void CopyTo(CustomKeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        if (array is null) throw new ArgumentNullException("array");
        if ((uint)arrayIndex > (uint)array.Length)
            throw new ArgumentOutOfRangeException(
                "index", "Index was out of range. Must be non-negative and less than or equal to the size of the "
                + "collection.");
        if (array.Length - arrayIndex < _source.Count)
            throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. "
                                        + "Check array index and length.");

        foreach (var pair in _source) array[arrayIndex++] = new CustomKeyValuePair<TKey, TValue>(pair.Key, pair.Value);
    }

    public bool Remove(CustomKeyValuePair<TKey, TValue> item)
    {
        return _source.Remove(new KeyValuePair<TKey, TValue>(item.Key, item.Value));
    }

    public ICustomEnumerator<CustomKeyValuePair<TKey, TValue>> GetEnumerator()
    {
        return new CustomInterfacePairWalker<TKey, TValue>(_source.GetEnumerator());
    }
}
