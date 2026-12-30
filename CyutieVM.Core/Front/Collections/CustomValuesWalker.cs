namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     The <see cref="CustomValuesEnumerator{TKey, TValue}" /> walk through the owned sequence interface.
/// </summary>
internal sealed class CustomValuesWalker<TKey, TValue> : ICustomEnumerator<TValue>
    where TKey : notnull
{
    private readonly CustomDictionary<TKey, TValue> _dictionary;
    private readonly int _version;
    private int _index;
    private TValue? _current;

    internal CustomValuesWalker(CustomDictionary<TKey, TValue> dictionary, int version)
    {
        _dictionary = dictionary;
        _version = version;
        _index = 0;
    }

    public TValue Current => _current!;

    public void CurrentInto(ref TValue into)
    {
        var held = _current!;
        into = held;
    }

    public bool ReportsCount()
    {
        return true;
    }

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
