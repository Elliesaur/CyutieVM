using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>Adapts the list's own enumerator to the framework interface for its view.</summary>
internal sealed class CustomListViewWalker<T> : IEnumerator<T>
    where T : class
{
    private readonly CustomList<T> _list;
    private ICustomEnumerator<T> _walker;

    internal CustomListViewWalker(CustomList<T> list)
    {
        _list = list;
        _walker = ((ICustomEnumerable<T>)list).GetEnumerator();
    }

    public T Current => _walker.Current;

    object IEnumerator.Current => Current;

    public bool MoveNext()
    {
        return _walker.MoveNext();
    }

    public void Reset()
    {
        _walker = ((ICustomEnumerable<T>)_list).GetEnumerator();
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
