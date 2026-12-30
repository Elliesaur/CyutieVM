namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks two sequences in turn. The second starts only when the first is done.</summary>
internal sealed class CustomConcatWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerable<T> _second;
    private ICustomEnumerator<T> _walker;
    private bool _onSecond;
    private T _current;

    internal CustomConcatWalker(ICustomEnumerator<T> first, ICustomEnumerable<T> second)
    {
        _walker = first;
        _second = second;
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
        while (true)
        {
            if (_walker.MoveNext())
            {
                _current = _walker.Current;
                return true;
            }

            if (_onSecond) break;

            _walker.Dispose();
            _walker = _second.GetEnumerator();
            _onSecond = true;
        }

        _current = default!;
        return false;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
