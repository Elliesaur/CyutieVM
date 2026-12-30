namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's read-only set interface for a program struct.</summary>
internal interface ICustomReadOnlySet<T> : ICustomReadOnlyCollection<T>
{
    bool Contains(T item);
}
