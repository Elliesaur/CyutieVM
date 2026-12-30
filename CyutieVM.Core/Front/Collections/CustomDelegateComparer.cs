namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's default equality comparer over a delegate type the program makes.</summary>
internal sealed class CustomDelegateComparer<T>
    where T : Delegate
{
    private static CustomDelegateComparer<T>? _default;

    public static CustomDelegateComparer<T> Default
    {
        get
        {
            if (_default is null) _default = new CustomDelegateComparer<T>();

            return _default;
        }
    }

    public bool Equals(T x, T y)
    {
        return x == y;
    }

    public int GetHashCode(T obj)
    {
        return Hash(obj);
    }

    // The clone retargets the call below to the hash of a delegate's two cells.
    private static int Hash(Delegate? value)
    {
        return value is null ? 0 : value.GetHashCode();
    }
}
