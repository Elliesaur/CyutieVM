namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the framework dictionary's key collection where a key or a value is a struct the program declares.
/// </summary>
internal sealed class CustomKeys<TKey, TValue> : ICustomReadOnlyCollection<TKey>, ICustomCollection<TKey>
    where TKey : notnull
{
    private const string Mutation = "Mutating a key collection derived from a dictionary is not allowed.";

    private readonly CustomDictionary<TKey, TValue> _dictionary;

    public CustomKeys(CustomDictionary<TKey, TValue> dictionary)
    {
        if (dictionary is null)
            throw new ArgumentNullException("dictionary");

        _dictionary = dictionary;
    }

    public int Count => _dictionary.Count;

    bool ICustomCollection<TKey>.IsReadOnly => true;

    void ICustomCollection<TKey>.Add(TKey item)
    {
        throw new NotSupportedException(Mutation);
    }

    void ICustomCollection<TKey>.Clear()
    {
        throw new NotSupportedException(Mutation);
    }

    bool ICustomCollection<TKey>.Remove(TKey item)
    {
        throw new NotSupportedException(Mutation);
    }

    /// <summary>Copies the keys into an array. A <c>null</c> collection throws what the framework throws.</summary>
    internal static TKey[] Snapshot(CustomKeys<TKey, TValue> source, string name)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        var keys = new TKey[source._dictionary.Count];
        var kept = 0;
        for (var at = 0; at < source._dictionary.Used; at++)
        {
            if (!source._dictionary.IsUsed(at)) continue;

            keys[kept] = source._dictionary.KeyAt(at);
            kept++;
        }

        return keys;
    }

    public bool Contains(TKey item)
    {
        return _dictionary.ContainsKey(item);
    }

    public void CopyTo(TKey[] array, int index)
    {
        if (array is null)
            throw new ArgumentNullException("array");

        if (index < 0 || index > array.Length)
            throw new ArgumentOutOfRangeException("index", "Non-negative number required.");

        if (array.Length - index < _dictionary.Count)
            throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");

        for (var at = 0; at < _dictionary.Used; at++)
        {
            if (!_dictionary.IsUsed(at)) continue;

            array[index] = _dictionary.KeyAt(at);
            index++;
        }
    }

    public CustomKeysEnumerator<TKey, TValue> GetEnumerator()
    {
        return new CustomKeysEnumerator<TKey, TValue>(_dictionary, _dictionary.Version, _dictionary.ZeroKey());
    }

    int ICustomReadOnlyCollection<TKey>.Count => _dictionary.Count;

    ICustomEnumerator<TKey> ICustomEnumerable<TKey>.GetEnumerator()
    {
        return new CustomKeysWalker<TKey, TValue>(_dictionary, _dictionary.Version);
    }
}
