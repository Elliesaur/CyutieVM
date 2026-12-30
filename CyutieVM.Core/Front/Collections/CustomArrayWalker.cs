namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks an array through the owned sequence interface like the framework's array enumerator.</summary>
internal sealed class CustomArrayWalker<T> : ICustomEnumerator<T>
{
    private readonly T[] _items;
    private int _index;

    internal CustomArrayWalker(T[] items)
    {
        _items = items;
        _index = -1;
    }

    public T Current
    {
        get
        {
            if ((uint)_index >= (uint)_items.Length)
                throw new InvalidOperationException(Misplaced());

            return _items[_index];
        }
    }

    public void CurrentInto(ref T into)
    {
        if ((uint)_index >= (uint)_items.Length)
            throw new InvalidOperationException(Misplaced());

        var held = _items[_index];
        into = held;
    }

    public bool ReportsCount()
    {
        return true;
    }

    public bool MoveNext()
    {
        var next = _index + 1;
        if ((uint)next < (uint)_items.Length)
        {
            _index = next;
            return true;
        }

        _index = _items.Length;
        return false;
    }

    public void Dispose()
    {
    }

    private string Misplaced()
    {
        if (_index < 0) return "Enumeration has not started. Call MoveNext.";

        return "Enumeration already finished.";
    }
}
