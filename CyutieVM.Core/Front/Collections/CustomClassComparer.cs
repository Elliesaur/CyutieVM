namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the default or comparison based comparer of a program class.</summary>
internal sealed class CustomClassComparer<T> : ICustomComparer<T>
    where T : class
{
    private readonly Comparison<T>? _comparison;

    private CustomClassComparer(Comparison<T>? comparison)
    {
        _comparison = comparison;
    }

    public static CustomClassComparer<T> Default => new(null);

    public static CustomClassComparer<T> Create(Comparison<T> comparison)
    {
        if (comparison is null)
            throw new ArgumentNullException(nameof(comparison));

        return new CustomClassComparer<T>(comparison);
    }

    public int Compare(T x, T y)
    {
        return _comparison is null ? Ordered(x, y) : _comparison(x, y);
    }

    // Each clone forwards this to GenericOrder if the class is IComparable<T> and to ObjectOrder otherwise.
    private static int Ordered(T x, T y)
    {
        throw new NotSupportedException();
    }

    private static int GenericOrder(T x, T y)
    {
        if (x is not null) return y is null ? 1 : ((IComparable<T>)x).CompareTo(y);

        return y is null ? 0 : -1;
    }

    // Matches the order of the non-generic Comparer.Default.
    private static int ObjectOrder(T x, T y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        if (x is IComparable left) return left.CompareTo(y);
        if (y is IComparable right) return -right.CompareTo(x);

        throw new ArgumentException("At least one object must implement IComparable.");
    }

    // The clone reports the framework's name for the comparer it replaces.
    internal string Text()
    {
        return "";
    }
}
