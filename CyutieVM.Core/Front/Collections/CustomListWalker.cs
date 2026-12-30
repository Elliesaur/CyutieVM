namespace CyutieVM.Core.Front.Collections;

/// <summary>The <see cref="CustomListEnumerator{T}" /> walk through the owned sequence interface.</summary>
internal sealed class CustomListWalker<T> : ICustomEnumerator<T>
{
    private readonly CustomList<T> _list;
    private readonly int _version;
    private T? _current;
    private int _index;

    internal CustomListWalker(CustomList<T> list, int version)
    {
        _list = list;
        _version = version;
        _index = 0;
    }

    public T Current => _current!;

    public void CurrentInto(ref T into)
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
        if (_version == _list.Version && _index < _list.Count)
        {
            _current = _list[_index];
            _index++;
            return true;
        }

        if (_version != _list.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        _index = _list.Count + 1;
        _current = _list.Zero();
        return false;
    }

    public void Dispose()
    {
    }
}
