namespace CyutieVM.Core.Vm;

/// <summary>Turns an exception type's name into the number both sides use in place of it.</summary>
public static class ExceptionNaming
{
    /// <summary>Hashes an exception type's namespace-qualified name.</summary>
    /// <param name="fullName">The type's namespace-qualified name.</param>
    /// <returns>The name's hash.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="fullName" /> is <c>null</c>.</exception>
    public static long Hash(string fullName)
    {
#if VMGUARDS
            if (fullName is null) throw new ArgumentNullException(nameof(fullName));
#endif

        var hash = 0xD43A90E12F6B5C47UL;
        foreach (var unit in fullName)
            hash = unchecked((hash ^ unit) * 0xA3B195354A39B70DUL);

        return unchecked((long)hash);
    }
}
