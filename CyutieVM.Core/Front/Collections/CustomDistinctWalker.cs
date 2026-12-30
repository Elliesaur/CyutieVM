namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks the distinct elements of a sequence in source order.</summary>
internal sealed class CustomDistinctWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly HashSet<T> _seen = new();
    private T _current;

    internal CustomDistinctWalker(ICustomEnumerator<T> walker)
    {
        _walker = walker;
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
            if (!_seen.Add(item)) continue;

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
