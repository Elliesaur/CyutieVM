namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks an <see cref="CustomList{T}" /> the way the framework list's own enumerator walks it.</summary>
internal struct CustomListEnumerator<T>
{
    private readonly CustomList<T> _list;
    private readonly int _version;
    private T _current;
    private int _index;

    internal CustomListEnumerator(CustomList<T> list, int version, T current)
    {
        _list = list;
        _version = version;
        _index = 0;
        _current = current;
    }

    public T Current => _current;

    public bool MoveNext()
    {
        if (_version == _list.Version && _index < _list.Count)
        {
            _current = _list[_index];
            _index++;
            return true;
        }

        return MoveNextRare();
    }

    public void Dispose()
    {
    }

    private bool MoveNextRare()
    {
        if (_version != _list.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        _index = _list.Count + 1;
        _current = _list.Zero();
        return false;
    }
}
