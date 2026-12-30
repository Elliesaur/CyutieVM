namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's equality comparer interface for a program struct.</summary>
internal interface ICustomEqualityComparer<T>
{
    bool Equals(T x, T y);

    int GetHashCode(T obj);
}
