namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a SelectMany and requests each inner sequence lazily.</summary>
internal sealed class CustomSelectManyWalker<T, TResult> : ICustomEnumerator<TResult>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, ICustomEnumerable<TResult>> _selector;
    private ICustomEnumerator<TResult>? _inner;
    private TResult _current;

    internal CustomSelectManyWalker(ICustomEnumerator<T> walker, Func<T, ICustomEnumerable<TResult>> selector)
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

    // As in the framework an inner walker is disposed before the next source element is read.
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

            _inner = _selector(_walker.Current).GetEnumerator();
        }
    }

    public void Dispose()
    {
        _inner?.Dispose();
        _inner = null;
        _walker.Dispose();
    }
}
