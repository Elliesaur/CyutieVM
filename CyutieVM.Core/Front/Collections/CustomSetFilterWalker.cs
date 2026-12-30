namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Walks the first sequence against a set of the second. A difference keeps what can be added to the set and an
///     intersection keeps what can be removed.
/// </summary>
internal sealed class CustomSetFilterWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly ICustomEnumerable<T> _second;
    private readonly bool _common;
    private HashSet<T>? _set;
    private T _current;

    internal CustomSetFilterWalker(ICustomEnumerator<T> first, ICustomEnumerable<T> second, bool common)
    {
        _walker = first;
        _second = second;
        _common = common;
        _current = default!;
    }

    public T Current => _current;

    public void CurrentInto(ref T into)
    {
        into = _current;
    }

    public bool ReportsCount()
    {
        return false;
    }

    public bool MoveNext()
    {
        if (_set is null)
        {
            _set = new HashSet<T>();
            var other = _second.GetEnumerator();
            try
            {
                while (other.MoveNext()) _set.Add(other.Current);
            }
            finally
            {
                other.Dispose();
            }
        }

        while (_walker.MoveNext())
        {
            var item = _walker.Current;
            if (!(_common ? _set.Remove(item) : _set.Add(item))) continue;

            _current = item;
            return true;
        }

        _current = default!;
        return false;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
