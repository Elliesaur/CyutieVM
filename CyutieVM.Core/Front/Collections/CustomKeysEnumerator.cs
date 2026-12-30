namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Walks the keys of an <see cref="CustomDictionary{TKey, TValue}" /> in the order the framework's key enumerator
///     does.
/// </summary>
internal struct CustomKeysEnumerator<TKey, TValue>
    where TKey : notnull
{
    private readonly CustomDictionary<TKey, TValue> _dictionary;
    private readonly int _version;
    private int _index;
    private TKey _current;

    internal CustomKeysEnumerator(CustomDictionary<TKey, TValue> dictionary, int version, TKey current)
    {
        _dictionary = dictionary;
        _version = version;
        _index = 0;
        _current = current;
    }

    public TKey Current => _current;

    public bool MoveNext()
    {
        if (_version != _dictionary.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        while (_index < _dictionary.Used)
        {
            var index = _index;
            _index++;
            if (!_dictionary.IsUsed(index)) continue;

            _current = _dictionary.KeyAt(index);
            return true;
        }

        _index = _dictionary.Used + 1;
        _current = _dictionary.ZeroKey();
        return false;
    }

    public void Dispose()
    {
    }
}
