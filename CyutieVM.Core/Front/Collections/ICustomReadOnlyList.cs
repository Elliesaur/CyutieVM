namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's read-only list interface for a program struct.</summary>
internal interface ICustomReadOnlyList<T> : ICustomReadOnlyCollection<T>
{
    void ItemInto(int index, ref T into);
}
