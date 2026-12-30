namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's enumerator interface where the element is a struct the program declares.</summary>
internal interface ICustomEnumerator<T>
{
    T Current { get; }

    void CurrentInto(ref T into);

    /// <summary>Determines whether the framework reports a count for the walked collection.</summary>
    bool ReportsCount();

    bool MoveNext();

    void Dispose();
}
