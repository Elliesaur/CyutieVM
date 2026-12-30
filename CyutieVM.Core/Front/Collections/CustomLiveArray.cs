using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>Passes an engine array to the framework for a deferred query. Later writes to the array are seen.</summary>
internal sealed class CustomLiveArray<T> : IEnumerable<T>, IEnumerator<T>
{
    private readonly T[] _items;
    private int _next;
    private T _current;

    private CustomLiveArray(T[] items)
    {
        _items = items;
        _current = default!;
    }

    public T Current => _current;

    object? IEnumerator.Current => _current;

    public static IEnumerable<T>? Of(T[]? items)
    {
        return items is null ? null : new CustomLiveArray<T>(items);
    }

    public IEnumerator<T> GetEnumerator()
    {
        return new CustomLiveArray<T>(_items);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public bool MoveNext()
    {
        if (_next < _items.Length)
        {
            _current = _items[_next++];
            return true;
        }

        _current = default!;
        return false;
    }

    public void Reset()
    {
        throw new NotSupportedException();
    }

    public void Dispose()
    {
    }
}
