using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>A lazy Zip of two program struct sequences into a framework sequence.</summary>
internal sealed class CustomForeignZip<TFirst, TSecond, TResult> : IEnumerable<TResult>, IEnumerator<TResult>
{
    private readonly ICustomEnumerable<TFirst> _first;
    private readonly ICustomEnumerable<TSecond> _second;
    private readonly Func<TFirst, TSecond, TResult> _selector;
    private ICustomEnumerator<TFirst>? _left;
    private ICustomEnumerator<TSecond>? _right;
    private TResult _current;

    internal CustomForeignZip(
        ICustomEnumerable<TFirst> first, ICustomEnumerable<TSecond> second, Func<TFirst, TSecond, TResult> selector)
    {
        _first = first;
        _second = second;
        _selector = selector;
        _current = default!;
    }

    public TResult Current => _current;

    object? IEnumerator.Current => _current;

    public IEnumerator<TResult> GetEnumerator()
    {
        return new CustomForeignZip<TFirst, TSecond, TResult>(_first, _second, _selector);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    // The second sequence advances only when the first had an element as in the framework.
    public bool MoveNext()
    {
        _left ??= _first.GetEnumerator();
        _right ??= _second.GetEnumerator();
        if (!_left.MoveNext() || !_right.MoveNext())
        {
            _current = default!;
            return false;
        }

        _current = _selector(_left.Current, _right.Current);
        return true;
    }

    public void Reset()
    {
        throw new NotSupportedException();
    }

    public void Dispose()
    {
        _left?.Dispose();
        _left = null;
        _right?.Dispose();
        _right = null;
    }
}
