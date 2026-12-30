namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's read-only collection interface for a program struct.</summary>
internal interface ICustomReadOnlyCollection<T> : ICustomEnumerable<T>
{
    int Count { get; }
}
