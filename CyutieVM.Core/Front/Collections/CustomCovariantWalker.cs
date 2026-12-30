namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a sequence of a derived class and returns each element as its base class.</summary>
internal sealed class CustomCovariantWalker<TFrom, TTo> : ICustomEnumerator<TTo>
    where TFrom : class, TTo
    where TTo : class
{
    private readonly ICustomEnumerator<TFrom> _walker;
    private TTo _current;

    internal CustomCovariantWalker(ICustomEnumerator<TFrom> walker)
    {
        _walker = walker;
        _current = default!;
    }

    public TTo Current => _current;

    public void CurrentInto(ref TTo into)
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

        _current = _walker.Current;
        return true;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
