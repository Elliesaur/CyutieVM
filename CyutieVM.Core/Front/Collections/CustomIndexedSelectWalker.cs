namespace CyutieVM.Core.Front.Collections;

internal sealed class CustomIndexedSelectWalker<T, TResult> : ICustomEnumerator<TResult>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, int, TResult> _selector;
    private TResult _current;
    private int _index = -1;

    internal CustomIndexedSelectWalker(ICustomEnumerator<T> walker, Func<T, int, TResult> selector)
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

    // The index is checked for overflow as in the framework.
    public bool MoveNext()
    {
        if (!_walker.MoveNext())
        {
            _current = default!;
            return false;
        }

        _index = checked(_index + 1);
        _current = _selector(_walker.Current, _index);
        return true;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
