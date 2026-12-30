namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's default equality comparer over a struct the program declares.</summary>
internal sealed class CustomEqualityComparer<T> : ICustomEqualityComparer<T>
    where T : IEquatable<T>
{
    private static CustomEqualityComparer<T>? _default;

    public static CustomEqualityComparer<T> Default
    {
        get
        {
            if (_default is null) _default = new CustomEqualityComparer<T>();

            return _default;
        }
    }

    public bool Equals(T x, T y)
    {
        return x.Equals(y);
    }

    public int GetHashCode(T obj)
    {
        return obj.GetHashCode();
    }
}
