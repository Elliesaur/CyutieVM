namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Walks an <see cref="CustomDictionary{TKey, TValue}" /> in the order the framework dictionary's enumerator does.
/// </summary>
internal struct CustomDictionaryEnumerator<TKey, TValue>
    where TKey : notnull
{
    private readonly CustomDictionary<TKey, TValue> _dictionary;
    private readonly int _version;
    private int _index;
    private CustomKeyValuePair<TKey, TValue> _current;

    internal CustomDictionaryEnumerator(CustomDictionary<TKey, TValue> dictionary, int version, CustomKeyValuePair<TKey, TValue> current)
    {
        _dictionary = dictionary;
        _version = version;
        _index = 0;
        _current = current;
    }

    public CustomKeyValuePair<TKey, TValue> Current => _current;

    public bool MoveNext()
    {
        if (_version != _dictionary.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        while (_index < _dictionary.Used)
        {
            var index = _index;
            _index++;
            if (!_dictionary.IsUsed(index)) continue;

            _current = new CustomKeyValuePair<TKey, TValue>(_dictionary.KeyAt(index), _dictionary.ValueAt(index));
            return true;
        }

        _index = _dictionary.Used + 1;
        _current = new CustomKeyValuePair<TKey, TValue>(_dictionary.ZeroKey(), _dictionary.ZeroValue());
        return false;
    }

    public void Dispose()
    {
    }
}
