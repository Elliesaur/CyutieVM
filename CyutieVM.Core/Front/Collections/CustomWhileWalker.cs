namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Walks the part of a sequence before or from the first element that fails a predicate. Later elements are not
///     tested.
/// </summary>
internal sealed class CustomWhileWalker<T> : ICustomEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;
    private readonly Func<T, bool> _predicate;
    private readonly bool _takes;
    private bool _failed;
    private T _current;

    internal CustomWhileWalker(ICustomEnumerator<T> walker, Func<T, bool> predicate, bool takes)
    {
        _walker = walker;
        _predicate = predicate;
        _takes = takes;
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
        while (!(_takes && _failed) && _walker.MoveNext())
        {
            var item = _walker.Current;
            if (!_failed) _failed = !_predicate(item);
            if (_failed == _takes) continue;

            _current = item;
            return true;
        }

        _current = default!;
        return false;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
