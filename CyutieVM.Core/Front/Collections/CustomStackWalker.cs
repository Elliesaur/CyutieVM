namespace CyutieVM.Core.Front.Collections;

/// <summary>The <see cref="CustomStackEnumerator{T}" /> walk through the owned sequence interface.</summary>
internal sealed class CustomStackWalker<T> : ICustomEnumerator<T>
{
    private readonly CustomStack<T> _stack;
    private readonly int _version;
    private int _index;
    private T? _current;
    private int _phase;

    internal CustomStackWalker(CustomStack<T> stack, int version)
    {
        _stack = stack;
        _version = version;
        _index = 0;
        _phase = 0;
    }

    public T Current => _current!;

    public void CurrentInto(ref T into)
    {
        var held = _current!;
        into = held;
    }

    public bool ReportsCount()
    {
        return false;
    }

    public bool MoveNext()
    {
        if (_version != _stack.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        if (_phase == 2) return false;

        if (_phase == 0)
        {
            _index = _stack.Count - 1;
            if (_index >= 0)
            {
                _phase = 1;
                _current = _stack.ElementAt(_index);
                return true;
            }

            _phase = 2;
            _current = _stack.Zero();
            return false;
        }

        _index--;
        if (_index >= 0)
        {
            _current = _stack.ElementAt(_index);
            return true;
        }

        _phase = 2;
        _current = _stack.Zero();
        return false;
    }

    public void Dispose()
    {
    }
}
