namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a projected sequence and projects each element lazily.</summary>
internal sealed class CustomSelectWalker<T, TResult> : ICustomEnumerator<TResult>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, TResult> _selector;
    private TResult _current;

    internal CustomSelectWalker(ICustomEnumerator<T> walker, Func<T, TResult> selector)
    {
        _walker = walker;
        _selector = selector;
        _current = default!;
    }

    public TResult Current => _current;

    public void CurrentInto(ref TResult into)
    {
        into = _current;
    }

    public bool ReportsCount()
    {
        return _walker.ReportsCount();
    }

    public bool MoveNext()
    {
        if (!_walker.MoveNext())
        {
            _current = default!;
            return false;
        }

        _current = _selector(_walker.Current);
        return true;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
