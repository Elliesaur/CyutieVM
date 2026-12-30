namespace CyutieVM.Core.Front.Collections;

/// <summary>The <see cref="CustomQueueEnumerator{T}" /> walk through the owned sequence interface.</summary>
internal sealed class CustomQueueWalker<T> : ICustomEnumerator<T>
{
    private readonly CustomQueue<T> _queue;
    private readonly int _version;
    private int _index;
    private T? _current;
    private int _phase;

    internal CustomQueueWalker(CustomQueue<T> queue, int version)
    {
        _queue = queue;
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
