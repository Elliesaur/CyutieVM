using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's default equality comparer over a class the program declares.</summary>
internal sealed class CustomClassEqualityComparer<T> : ICustomEqualityComparer<T>
    where T : class
{
    private static CustomClassEqualityComparer<T>? _default;

    public static CustomClassEqualityComparer<T> Default
    {
        get
        {
            if (_default is null) _default = new CustomClassEqualityComparer<T>();

            return _default;
        }
    }

    public bool Equals(T x, T y)
    {
        if (x is null) return y is null;

        return y is not null && Equated(x, y);
    }

    public int GetHashCode(T obj)
    {
        return obj is null ? 0 : Hashed(obj);
    }

    // Each clone keeps one strategy below. The choice goes in the order IEquatable<T>, an overridden Equals and
    // reference equality.
    private static bool Equated(T x, T y)
    {
        throw new NotSupportedException();
    }

    // The class's GetHashCode where its hierarchy overrides it and the identity hash otherwise.
    private static int Hashed(T obj)
    {
        throw new NotSupportedException();
    }

    private static bool GenericEquated(T x, T y)
    {
        return ((IEquatable<T>)x).Equals(y);
    }

    private static bool ObjectEquated(T x, T y)
    {
        return x.Equals(y);
    }

    private static bool ReferenceEquated(T x, T y)
    {
        return ReferenceEquals(x, y);
    }

    private static int ObjectHashed(T obj)
    {
        return obj.GetHashCode();
    }

    private static int IdentityHashed(T obj)
    {
        return RuntimeHelpers.GetHashCode(obj);
    }
}
