using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Passes an engine collection of a framework element type to the framework. Reads and writes go to the source.
/// </summary>
internal sealed class CustomForeignCollection<T> : ICollection<T>
{
    private readonly ICustomCollection<T> _source;

    private CustomForeignCollection(ICustomCollection<T> source)
    {
        _source = source;
    }

    public int Count => _source.Count;

    public bool IsReadOnly => _source.IsReadOnly;

    public static ICollection<T>? Of(ICustomCollection<T>? source)
    {
        return source is null ? null : new CustomForeignCollection<T>(source);
    }

    public void Add(T item)
    {
        _source.Add(item);
    }

    public void Clear()
    {
        _source.Clear();
    }

    public bool Contains(T item)
    {
        return _source.Contains(item);
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        _source.CopyTo(array, arrayIndex);
    }

    public bool Remove(T item)
    {
        return _source.Remove(item);
    }

    public IEnumerator<T> GetEnumerator()
    {
        return CustomForeignSequence<T>.Of(_source)!.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}
