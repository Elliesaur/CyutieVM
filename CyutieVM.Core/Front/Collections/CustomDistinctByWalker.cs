namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks the elements of a sequence whose key no element earlier in the same walk had.</summary>
internal sealed class CustomDistinctByWalker<T, TKey> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, TKey> _keySelector;
    private readonly HashSet<TKey> _seen = new();
    private T _current;

    internal CustomDistinctByWalker(ICustomEnumerator<T> walker, Func<T, TKey> keySelector)
    {
        _walker = walker;
        _keySelector = keySelector;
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
        while (_walker.MoveNext())
        {
            var item = _walker.Current;
            if (!_seen.Add(_keySelector(item))) continue;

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
