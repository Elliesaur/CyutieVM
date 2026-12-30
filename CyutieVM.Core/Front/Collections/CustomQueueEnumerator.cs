namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a <see cref="CustomQueue{T}" /> from its head.</summary>
internal struct CustomQueueEnumerator<T>
{
    private readonly CustomQueue<T> _queue;
    private readonly int _version;
    private int _index;
    private T _current;
    private int _phase;

    internal CustomQueueEnumerator(CustomQueue<T> queue, int version, T current)
    {
        _queue = queue;
        _version = version;
        _index = 0;
        _phase = 0;
        _current = current;
    }

    public T Current => _current;

    public bool MoveNext()
    {
        if (_version != _queue.Version)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        if (_phase == 2) return false;

        if (_phase == 0)
        {
            _phase = 1;
            _index = 0;
        }
        else
        {
            _index++;
        }

        if (_index == _queue.Count)
        {
            _phase = 2;
            _current = _queue.Zero();
            return false;
        }

        _current = _queue.ElementAt(_index);
        return true;
    }

    public void Dispose()
    {
    }
}
