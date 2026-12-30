namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Copies an array of a program reference type into a host array where <c>object[]</c> is expected. Object arrays
///     are always the host's.
/// </summary>
internal static class ObjectArrays
{
    // Writes to the copy do not reach the original array.
    public static object?[]? FromCovariant<T>(T[]? source)
        where T : class
    {
        if (source is null) return null;

        var copy = GC.AllocateUninitializedArray<object?>(source.Length);
        for (var at = 0; at < source.Length; at++) copy[at] = source[at];

        return copy;
    }
}
