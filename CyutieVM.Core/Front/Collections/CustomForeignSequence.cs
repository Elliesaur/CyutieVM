using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Passes an engine sequence of a framework element type to the framework. Each enumeration walks the source again.
/// </summary>
internal sealed class CustomForeignSequence<T> : IEnumerable<T>, IEnumerator<T>
{
    private readonly ICustomEnumerable<T> _source;
    private ICustomEnumerator<T>? _walker;
    private T _current;

    private CustomForeignSequence(ICustomEnumerable<T> source)
    {
        _source = source;
        _current = default!;
    }

    public T Current => _current;

    object? IEnumerator.Current => _current;

    public static IEnumerable<T>? Of(ICustomEnumerable<T>? source)
    {
        return source is null ? null : new CustomForeignSequence<T>(source);
    }

    public IEnumerator<T> GetEnumerator()
    {
        return new CustomForeignSequence<T>(_source);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public bool MoveNext()
    {
        _walker ??= _source.GetEnumerator();
        if (!_walker.MoveNext())
        {
            _current = default!;
            return false;
        }

        _current = _walker.Current;
        return true;
    }

    public void Reset()
    {
        throw new NotSupportedException();
    }

    public void Dispose()
    {
        _walker?.Dispose();
        _walker = null;
    }
}
