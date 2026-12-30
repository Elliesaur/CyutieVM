namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a host or program class enumerator through the owned interface.</summary>
internal sealed class CustomInterfaceWalker<T> : ICustomEnumerator<T>
{
    private readonly IEnumerator<T> _walker;
    private T _current;

    internal CustomInterfaceWalker(IEnumerator<T> walker)
    {
        _walker = walker;
        _current = default!;
    }

    // Each element is read from the framework once and every read of Current returns the same value.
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
