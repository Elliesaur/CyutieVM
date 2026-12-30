namespace CyutieVM.Core.Front.Collections;

internal sealed class CustomIndexedSelectManyWalker<T, TResult> : ICustomEnumerator<TResult>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, int, ICustomEnumerable<TResult>> _selector;
    private ICustomEnumerator<TResult>? _inner;
    private TResult _current;
    private int _index = -1;

    internal CustomIndexedSelectManyWalker(ICustomEnumerator<T> walker,
        Func<T, int, ICustomEnumerable<TResult>> selector)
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
        return false;
    }

    // Like the framework this disposes an inner walker before reading the next source element and checks the index for
    // overflow.
    public bool MoveNext()
    {
        while (true)
        {
            if (_inner is not null)
            {
                if (_inner.MoveNext())
                {
                    _current = _inner.Current;
                    return true;
                }

                _inner.Dispose();
                _inner = null;
            }

            if (!_walker.MoveNext())
            {
                _current = default!;
                return false;
            }

            _index = checked(_index + 1);
            _inner = _selector(_walker.Current, _index).GetEnumerator();
        }
    }

    public void Dispose()
    {
        _inner?.Dispose();
        _inner = null;
        _walker.Dispose();
    }
}
