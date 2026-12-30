namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the members that copy a list or sequence into an array of a program type. The host cannot make or write
///     such arrays.
/// </summary>
internal static class OwnArrayRoutines
{
    private const string BadRange =
        "Offset and length were out of bounds for the array or count is greater than the number of elements "
        + "from index to the end of the source collection.";

    public static T[] ToArray<T>(List<T> list)
    {
        var array = new T[list.Count];
        for (var at = 0; at < array.Length; at++) array[at] = list[at];

        return array;
    }

    public static T[] ToArray<T>(IEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var array = new T[4];
        var count = 0;
        foreach (var item in source)
        {
            if (count == array.Length) array = Resized(array, count * 2);
            array[count++] = item;
        }

        return count == array.Length ? array : Resized(array, count);
    }

    public static void CopyTo<T>(List<T> list, T[] array)
    {
        CopyTo(list, array, 0);
    }

    public static void CopyTo<T>(List<T> list, T[] array, int arrayIndex)
    {
        Copy(list, 0, array, arrayIndex, list.Count);
    }

    public static void CopyTo<T>(List<T> list, int index, T[] array, int arrayIndex, int count)
    {
        if (list.Count - index < count) throw new ArgumentException(BadRange);

        Copy(list, index, array, arrayIndex, count);
    }

    /// <summary>Returns a copy of an array cut or filled out to a length.</summary>
    internal static T[] Resized<T>(T[] array, int length)
    {
        var resized = new T[length];
        for (var at = 0; at < length && at < array.Length; at++) resized[at] = array[at];

        return resized;
    }

    /// <summary>
    ///     Copies part of a list into an array with the framework's checks. The list's storage counts as long as its
    ///     capacity.
    /// </summary>
    internal static void Copy<T>(List<T> list, int sourceIndex, T[] destination, int destinationIndex, int length)
    {
        if (destination is null) throw new ArgumentNullException("destinationArray");

        if (length < 0)
            throw new ArgumentOutOfRangeException(
                "length", length, "length ('" + length + "') must be a non-negative value.");

        if (sourceIndex < 0)
            throw new ArgumentOutOfRangeException(
                "sourceIndex", sourceIndex,
                "sourceIndex ('" + sourceIndex + "') must be greater than or equal to '0'.");

        if ((uint)(sourceIndex + length) > (uint)list.Capacity)
            throw new ArgumentException(
                "Source array was not long enough. Check the source index, length, and the array's lower bounds.",
                "sourceArray");

        if (destinationIndex < 0)
            throw new ArgumentOutOfRangeException(
                "destinationIndex", destinationIndex,
                "destinationIndex ('" + destinationIndex + "') must be greater than or equal to '0'.");

        if ((uint)(destinationIndex + length) > (uint)destination.Length)
            throw new ArgumentException(
                "Destination array was not long enough. Check the destination index, length, and the array's lower "
                + "bounds.",
                "destinationArray");

        for (var at = 0; at < length; at++) destination[destinationIndex + at] = list[sourceIndex + at];
    }
}
