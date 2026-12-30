namespace CyutieVM.Core.Front.Collections;

/// <summary>The <see cref="CustomHashSetEnumerator{T}" /> walk through the owned sequence interface.</summary>
internal sealed class CustomHashSetWalker<T> : ICustomEnumerator<T>
    where T : notnull
{
    private readonly CustomHashSet<T> _set;
    private readonly int _version;
    private int _index;
    private T? _current;

    internal CustomHashSetWalker(CustomHashSet<T> set, int version)
    {
        _set = set;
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
