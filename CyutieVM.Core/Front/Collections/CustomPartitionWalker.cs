namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks the taken part of a sequence after the skipped elements.</summary>
internal sealed class CustomPartitionWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;
    private int _skipping;
    private int _taking;
    private T _current;

    internal CustomPartitionWalker(ICustomEnumerator<T> walker, int skipped, int taken)
    {
        _walker = walker;
        _skipping = skipped;
        _taking = taken;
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
        while (_skipping > 0)
        {
            if (!_walker.MoveNext())
            {
                _skipping = 0;
                _taking = 0;
            }
            else
            {
                _skipping--;
            }
        }

        if (_taking > 0 && _walker.MoveNext())
        {
            _taking--;
            _current = _walker.Current;
            return true;
        }

        _taking = 0;
        _current = default!;
        return false;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
