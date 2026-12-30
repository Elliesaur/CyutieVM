using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Wraps an owned list of arrays as a framework read only list. Later changes to the list show through.
/// </summary>
internal sealed class CustomListView<T> : IReadOnlyList<T>
    where T : class
{
    private readonly CustomList<T> _list;

    private CustomListView(CustomList<T> list)
    {
        _list = list;
    }

    public int Count => _list.Count;

    public T this[int index] => _list[index];

    public static CustomListView<T>? Of(CustomList<T>? list)
    {
        return list is null ? null : new CustomListView<T>(list);
    }

    public IEnumerator<T> GetEnumerator()
    {
        return new CustomListViewWalker<T>(_list);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}
