using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces framework members that copy, clone, resize or walk arrays with routines over the engine's own arrays.
///     The host would only see a copy.
/// </summary>
internal static class ArrayRoutines
{
    private const string NeedNonNegative = "Non-negative number required.";

    private const string BelowLowerBound = "Number was less than the array's lower bound in the first dimension.";

    private const string SourceTooShort =
        "Source array was not long enough. Check the source index, length, and the array's lower bounds.";

    private const string DestinationTooShort =
        "Destination array was not long enough. Check the destination index, length, and the array's lower bounds.";

    public static void Copy<T>(T[] sourceArray, T[] destinationArray, int length)
    {
        if (sourceArray is null) throw new ArgumentNullException(nameof(sourceArray));
        if (destinationArray is null) throw new ArgumentNullException(nameof(destinationArray));

        Copy(sourceArray, 0, destinationArray, 0, length);
    }

    // Overlapping runs of one array must copy as if through a buffer like the framework's memmove.
    public static void Copy<T>(T[] sourceArray, int sourceIndex, T[] destinationArray, int destinationIndex, int length)
    {
        if (sourceArray is null) throw new ArgumentNullException(nameof(sourceArray));
        if (destinationArray is null) throw new ArgumentNullException(nameof(destinationArray));
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length), NeedNonNegative);
        if (sourceIndex < 0) throw new ArgumentOutOfRangeException(nameof(sourceIndex), BelowLowerBound);
        if (destinationIndex < 0) throw new ArgumentOutOfRangeException(nameof(destinationIndex), BelowLowerBound);
        if (sourceIndex > sourceArray.Length - length) throw new ArgumentException(SourceTooShort, nameof(sourceArray));
        if (destinationIndex > destinationArray.Length - length)
            throw new ArgumentException(DestinationTooShort, nameof(destinationArray));

        if (ReferenceEquals(sourceArray, destinationArray) && sourceIndex < destinationIndex)
            for (var at = length - 1; at >= 0; at--)
                destinationArray[destinationIndex + at] = sourceArray[sourceIndex + at];
        else
            for (var at = 0; at < length; at++)
                destinationArray[destinationIndex + at] = sourceArray[sourceIndex + at];
    }

    // The copy has the array type to leave the caller's cast nothing to test.
    public static T[] Clone<T>(T[] source)
    {
        var copy = new T[source.Length];
        Copy(source, 0, copy, 0, source.Length);

        return copy;
    }

    public static IEnumerator GetEnumerator<T>(T[] source)
    {
        foreach (var element in source) yield return element;
    }

    public static void CopyTo<T>(T[] source, T[] array, int index)
    {
        Copy(source, 0, array, index, source.Length);
    }

    public static void Resize<T>(ref T[]? array, int newSize)
    {
        if (newSize < 0) throw new ArgumentOutOfRangeException(nameof(newSize), NeedNonNegative);

        var held = array;
        if (held is null)
        {
            array = new T[newSize];

            return;
        }

        if (held.Length == newSize) return;

        var resized = new T[newSize];
        Copy(held, 0, resized, 0, Math.Min(newSize, held.Length));
        array = resized;
    }
}
