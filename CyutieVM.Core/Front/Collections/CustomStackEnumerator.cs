namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a <see cref="CustomStack{T}" /> from its top.</summary>
internal struct CustomStackEnumerator<T>
{
    private readonly CustomStack<T> _stack;
    private readonly int _version;
    private int _index;
    private T _current;
    private int _phase;

    internal CustomStackEnumerator(CustomStack<T> stack, int version, T current)
    {
        _stack = stack;
        _version = version;
        _index = 0;
        _phase = 0;
        _current = current;
    }

    public T Current => _current;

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
