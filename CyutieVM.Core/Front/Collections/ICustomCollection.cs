namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the framework's collection interface for a rebuilt collection of an engine owned element.
/// </summary>
internal interface ICustomCollection<T> : ICustomEnumerable<T>
{
    int Count { get; }

    bool IsReadOnly { get; }

    void Add(T item);

    void Clear();

    bool Contains(T item);

    void CopyTo(T[] array, int arrayIndex);

    bool Remove(T item);
}
