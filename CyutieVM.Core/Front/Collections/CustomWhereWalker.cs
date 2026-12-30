namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a filtered sequence and tests each element lazily.</summary>
internal sealed class CustomWhereWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, bool> _predicate;
    private T _current;

    internal CustomWhereWalker(ICustomEnumerator<T> walker, Func<T, bool> predicate)
    {
        _walker = walker;
        _predicate = predicate;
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
            if (!_predicate(item)) continue;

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
