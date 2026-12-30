namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Walks the values of a <see cref="CustomDictionary{TKey, TValue}" /> in the order of the framework's value
///     enumerator.
/// </summary>
internal struct CustomValuesEnumerator<TKey, TValue>
    where TKey : notnull
{
    private readonly CustomDictionary<TKey, TValue> _dictionary;
    private readonly int _version;
    private int _index;
    private TValue _current;

    internal CustomValuesEnumerator(CustomDictionary<TKey, TValue> dictionary, int version, TValue current)
    {
        _dictionary = dictionary;
        _version = version;
        _index = 0;
        _current = current;
    }

    public TValue Current => _current;

    public bool MoveNext()
    {
        if (_version != _dictionary.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        while (_index < _dictionary.Used)
        {
            var index = _index;
            _index++;
            if (!_dictionary.IsUsed(index)) continue;

            _current = _dictionary.ValueAt(index);
            return true;
        }

        _index = _dictionary.Used + 1;
        _current = _dictionary.ZeroValue();
        return false;
    }

    public void Dispose()
    {
    }
}
