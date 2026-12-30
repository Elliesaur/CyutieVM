namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the default or comparison based comparer of a program struct.</summary>
internal sealed class CustomComparer<T> : ICustomComparer<T>
    where T : IComparable<T>
{
    private readonly Comparison<T>? _comparison;

    private CustomComparer(Comparison<T>? comparison)
    {
        _comparison = comparison;
    }

    public static CustomComparer<T> Default => new(null);

    public static CustomComparer<T> Create(Comparison<T> comparison)
    {
        if (comparison is null)
            throw new ArgumentNullException(nameof(comparison));

        return new CustomComparer<T>(comparison);
    }

    public int Compare(T x, T y)
    {
        if (_comparison is null) return x.CompareTo(y);

        return _comparison(x, y);
    }

    // The clone reports the framework's name for the comparer it replaces.
    internal string Text()
    {
        return "";
    }
}
