namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the framework's members over list storage with calls to the list itself. The engine cannot reach the
///     storage.
/// </summary>
internal static class ListRoutines
{
    public static void SetCount<T>(List<T> list, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        while (list.Count > count) list.RemoveAt(list.Count - 1);
        while (list.Count < count) list.Add(default!);
    }

    /// <summary>Copies a span into part of a list.</summary>
    public static void CopyRange<T>(ReadOnlySpan<T> source, List<T> list, int start, int length)
    {
        if ((uint)start > (uint)list.Count || (uint)length > (uint)(list.Count - start))
            throw new ArgumentOutOfRangeException();
        if (source.Length > length) throw new ArgumentException("Destination is too short.", "destination");

        for (var at = 0; at < source.Length; at++) list[start + at] = source[at];
    }
}
