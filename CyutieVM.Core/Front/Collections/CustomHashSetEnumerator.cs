namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks an <see cref="CustomHashSet{T}" /> in the order the framework hash set's enumerator does.</summary>
internal struct CustomHashSetEnumerator<T>
    where T : notnull
{
    private readonly CustomHashSet<T> _set;
    private readonly int _version;
    private int _index;
    private T _current;

    internal CustomHashSetEnumerator(CustomHashSet<T> set, int version, T current)
    {
        _set = set;
        _version = version;
        _index = 0;
        _current = current;
    }

    public T Current => _current;

    public bool MoveNext()
    {
        if (_version != _set.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        while (_index < _set.Used)
        {
            var index = _index;
            _index++;
            if (!_set.IsUsed(index)) continue;

            _current = _set.ItemAt(index);
            return true;
        }

        _index = _set.Used + 1;
        _current = _set.Zero();
        return false;
    }

    public void Dispose()
    {
    }
}
