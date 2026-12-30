namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework dictionary's value collection where a key or a value is a program struct.</summary>
internal sealed class CustomValues<TKey, TValue> : ICustomReadOnlyCollection<TValue>, ICustomCollection<TValue>
    where TKey : notnull
{
    private const string Mutation = "Mutating a value collection derived from a dictionary is not allowed.";

    private readonly CustomDictionary<TKey, TValue> _dictionary;

    public CustomValues(CustomDictionary<TKey, TValue> dictionary)
    {
        if (dictionary is null)
            throw new ArgumentNullException("dictionary");

        _dictionary = dictionary;
    }

    public int Count => _dictionary.Count;

    bool ICustomCollection<TValue>.IsReadOnly => true;

    void ICustomCollection<TValue>.Add(TValue item)
    {
        throw new NotSupportedException(Mutation);
    }

    void ICustomCollection<TValue>.Clear()
    {
        throw new NotSupportedException(Mutation);
    }

    bool ICustomCollection<TValue>.Remove(TValue item)
    {
        throw new NotSupportedException(Mutation);
    }

    bool ICustomCollection<TValue>.Contains(TValue item)
    {
        return _dictionary.ContainsValue(item);
    }

    /// <summary>Copies the values into an array. A <c>null</c> collection throws what the framework throws.</summary>
    internal static TValue[] Snapshot(CustomValues<TKey, TValue> source, string name)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        var values = new TValue[source._dictionary.Count];
        var kept = 0;
        for (var at = 0; at < source._dictionary.Used; at++)
        {
            if (!source._dictionary.IsUsed(at)) continue;

            values[kept] = source._dictionary.ValueAt(at);
            kept++;
        }

        return values;
    }

    public void CopyTo(TValue[] array, int index)
    {
        if (array is null)
            throw new ArgumentNullException("array");

        if ((uint)index > (uint)array.Length)
            throw new ArgumentOutOfRangeException("index", "Non-negative number required.");

        if (array.Length - index < _dictionary.Count)
            throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");

        for (var at = 0; at < _dictionary.Used; at++)
        {
            if (!_dictionary.IsUsed(at)) continue;

            array[index] = _dictionary.ValueAt(at);
            index++;
        }
    }

    public CustomValuesEnumerator<TKey, TValue> GetEnumerator()
    {
        return new CustomValuesEnumerator<TKey, TValue>(_dictionary, _dictionary.Version, _dictionary.ZeroValue());
    }

    int ICustomReadOnlyCollection<TValue>.Count => _dictionary.Count;

    ICustomEnumerator<TValue> ICustomEnumerable<TValue>.GetEnumerator()
    {
        return new CustomValuesWalker<TKey, TValue>(_dictionary, _dictionary.Version);
    }
}
