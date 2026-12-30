namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's list interface for a rebuilt list of an engine owned element.</summary>
internal interface ICustomList<T> : ICustomCollection<T>
{
    T this[int index] { get; set; }

    int IndexOf(T item);

    void Insert(int index, T item);

    void RemoveAt(int index);
}
