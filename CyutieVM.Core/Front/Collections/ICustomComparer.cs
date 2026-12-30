namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's comparer interface for a program struct.</summary>
internal interface ICustomComparer<T>
{
    int Compare(T x, T y);
}
