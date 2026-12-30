namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's sequence interface where the element is a struct the program declares.</summary>
internal interface ICustomEnumerable<T>
{
    ICustomEnumerator<T> GetEnumerator();
}
