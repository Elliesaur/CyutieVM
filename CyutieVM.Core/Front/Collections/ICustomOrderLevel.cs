namespace CyutieVM.Core.Front.Collections;

/// <summary>One key an ordering sorts by.</summary>
internal interface ICustomOrderLevel<T>
{
    void Prepare(T[] items);

    int Compare(int left, int right);
}
