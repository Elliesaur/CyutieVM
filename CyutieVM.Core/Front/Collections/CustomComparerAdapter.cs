namespace CyutieVM.Core.Front.Collections;

/// <summary>Wraps a comparer so a comparison delegate can reference a non-virtual method.</summary>
internal sealed class CustomComparerAdapter<T>
{
    private readonly IComparer<T> _comparer;

    public CustomComparerAdapter(IComparer<T> comparer)
    {
        _comparer = comparer;
    }

    public int Compare(T x, T y)
    {
        return _comparer.Compare(x, y);
    }
}
