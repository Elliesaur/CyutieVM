using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>A lazy Select from a program struct sequence to a framework sequence.</summary>
internal sealed class CustomForeignSelect<T, TResult> : IEnumerable<TResult>, IEnumerator<TResult>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, TResult> _selector;
    private ICustomEnumerator<T>? _walker;
    private TResult _current;

    internal CustomForeignSelect(ICustomEnumerable<T> source, Func<T, TResult> selector)
    {
        _source = source;
        _selector = selector;
        _current = default!;
    }

    public TResult Current => _current;

    object? IEnumerator.Current => _current;

    public IEnumerator<TResult> GetEnumerator()
    {
        return new CustomForeignSelect<T, TResult>(_source, _selector);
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

        _current = _selector(_walker.Current);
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
