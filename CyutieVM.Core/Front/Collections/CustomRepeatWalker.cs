namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks one element a number of times.</summary>
internal sealed class CustomRepeatWalker<T> : ICustomEnumerator<T>
{
    private readonly T _element;
    private int _left;
    private T _current;

    internal CustomRepeatWalker(T element, int count)
    {
        _element = element;
        _left = count;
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
        if (_left > 0)
        {
            _left--;
            _current = _element;
            return true;
        }

        _current = default!;
        return false;
    }

    public void Dispose()
    {
    }
}
