using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>A lazy SelectMany from a program struct sequence to a framework sequence.</summary>
internal sealed class CustomForeignSelectMany<T, TResult> : IEnumerable<TResult>, IEnumerator<TResult>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, IEnumerable<TResult>> _selector;
    private ICustomEnumerator<T>? _walker;
    private IEnumerator<TResult>? _inner;
    private TResult _current;

    internal CustomForeignSelectMany(ICustomEnumerable<T> source, Func<T, IEnumerable<TResult>> selector)
    {
        _source = source;
        _selector = selector;
        _current = default!;
    }

    public TResult Current => _current;

    object? IEnumerator.Current => _current;

    public IEnumerator<TResult> GetEnumerator()
    {
        return new CustomForeignSelectMany<T, TResult>(_source, _selector);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public bool MoveNext()
    {
        _walker ??= _source.GetEnumerator();
        while (true)
        {
            if (_inner is not null)
            {
                if (_inner.MoveNext())
                {
                    _current = _inner.Current;
                    return true;
                }

                _inner.Dispose();
                _inner = null;
            }

            if (!_walker.MoveNext())
            {
                _current = default!;
                return false;
            }

            _inner = _selector(_walker.Current).GetEnumerator();
        }
    }

    public void Reset()
    {
        throw new NotSupportedException();
    }

    public void Dispose()
    {
        _inner?.Dispose();
        _inner = null;
        _walker?.Dispose();
        _walker = null;
    }
}
