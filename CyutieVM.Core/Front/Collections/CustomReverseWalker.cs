namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a sequence from its last element. The first step reads the whole source.</summary>
internal sealed class CustomReverseWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerable<T> _source;
    private List<T>? _buffer;
    private int _at;
    private T _current;

    internal CustomReverseWalker(ICustomEnumerable<T> source)
    {
        _source = source;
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
        if (_buffer is null)
        {
            _buffer = new List<T>();
            var walker = _source.GetEnumerator();
            try
            {
                while (walker.MoveNext()) _buffer.Add(walker.Current);
            }
            finally
            {
                walker.Dispose();
            }

            _at = _buffer.Count;
        }

        if (_at > 0)
        {
            _current = _buffer[--_at];
            return true;
        }

        _current = default!;
        return false;
    }

    public void Dispose()
    {
    }
}
