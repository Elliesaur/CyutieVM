namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Walks a sequence as another type. It either skips null and other types like OfType or casts each element like
///     Cast.
/// </summary>
internal sealed class CustomCastWalker<TSource, TResult> : ICustomEnumerator<TResult>
    where TSource : class
{
    private readonly ICustomEnumerator<TSource> _walker;
    private readonly bool _filters;
    private TResult _current;

    internal CustomCastWalker(ICustomEnumerator<TSource> walker, bool filters)
    {
        _walker = walker;
        _filters = filters;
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

    public bool MoveNext()
    {
        while (_walker.MoveNext())
        {
            object? item = _walker.Current;
            if (item is TResult result)
            {
                _current = result;
                return true;
            }

            if (_filters) continue;

            _current = (TResult)item!;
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
