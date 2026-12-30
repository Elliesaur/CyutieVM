namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's array members over a struct or a class the program declares.</summary>
internal static class CustomArrayRoutines<T>
{
    public static void Reverse(T[] array)
    {
        if (array is null) throw new ArgumentNullException("array");

        for (int low = 0, high = array.Length - 1; low < high; low++, high--)
        {
            var held = array[low];
            array[low] = array[high];
            array[high] = held;
        }
    }

    // A list sorts with the same algorithm as an array and equal elements end in the same order. The result is read
    // back element by element because the host's list cannot copy into an array of program objects.
    public static void Sort(T[] array)
    {
        if (array is null) throw new ArgumentNullException("array");

        var list = new List<T>(array);
        list.Sort();
        for (var at = 0; at < array.Length; at++) array[at] = list[at];
    }

    public static void Sort(T[] array, Comparison<T> comparison)
    {
        if (array is null) throw new ArgumentNullException("array");
        if (comparison is null) throw new ArgumentNullException("comparison");

        var list = new List<T>(array);
        list.Sort(comparison);
        for (var at = 0; at < array.Length; at++) array[at] = list[at];
    }

    public static void Sort(T[] array, IComparer<T> comparer)
    {
        if (array is null) throw new ArgumentNullException("array");

        Sort(array, 0, array.Length, comparer);
    }

    public static void Sort(T[] array, int index, int length)
    {
        Sort(array, index, length, null!);
    }

    // Only the range is sorted with the same algorithm over the same elements as the framework's span.
    public static void Sort(T[] array, int index, int length, IComparer<T> comparer)
    {
        if (array is null) throw new ArgumentNullException("array");
        if (index < 0 || length < 0)
            throw new ArgumentOutOfRangeException(length < 0 ? "length" : "index", "Non-negative number required.");
        if (array.Length - index < length)
            throw new ArgumentException(
                "Offset and length were out of bounds for the array or count is greater than the number of elements "
                + "from index to the end of the source collection.");
        if (length < 2) return;

        var list = new List<T>(length);
        for (var at = 0; at < length; at++) list.Add(array[index + at]);
        list.Sort(comparer);
        for (var at = 0; at < length; at++) array[index + at] = list[at];
    }

    public static int IndexOf(T[] array, T value)
    {
        if (array is null) throw new ArgumentNullException("array");

        var comparer = EqualityComparer<T>.Default;
        for (var at = 0; at < array.Length; at++)
            if (comparer.Equals(array[at], value))
                return at;

        return -1;
    }

    public static bool Exists(T[] array, Predicate<T> match)
    {
        return FindIndex(array, match) >= 0;
    }

    public static T Find(T[] array, Predicate<T> match)
    {
        var at = FindIndex(array, match);

        return at >= 0 ? array[at] : default!;
    }

    public static int FindIndex(T[] array, Predicate<T> match)
    {
        if (array is null) throw new ArgumentNullException("array");
        if (match is null) throw new ArgumentNullException("match");

        for (var at = 0; at < array.Length; at++)
            if (match(array[at]))
                return at;

        return -1;
    }

    public static void Fill(T[] array, T value)
    {
        if (array is null) throw new ArgumentNullException("array");

        for (var at = 0; at < array.Length; at++) array[at] = value;
    }
}
