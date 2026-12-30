namespace CyutieVM.Core.Front.Collections;

/// <summary>Reads a sequence that the program only uses through an interface.</summary>
internal static class CustomSequence<T>
{
    /// <summary>
    ///     Copies a sequence into an array of its own length. A <c>null</c> sequence throws what the framework throws.
    /// </summary>
    internal static T[] Gather(IEnumerable<T> source, string name)
    {
        bool counted;

        return Gather(source, name, out counted);
    }

    /// <summary>Copies a sequence into an array and reports whether the framework has a count for it.</summary>
    internal static T[] Gather(IEnumerable<T> source, string name, out bool counted)
    {
        if (source is null)
            throw new ArgumentNullException(name);

        var walker = source.GetEnumerator();
        try
        {
            counted = Counts(walker);

            return Drain(walker);
        }
        finally
        {
            walker.Dispose();
        }
    }

    /// <summary>Copies the remaining elements of a walker into an array.</summary>
    internal static T[] Drain(IEnumerator<T> walker)
    {
        var items = new T[0];
        var size = 0;
        while (walker.MoveNext())
        {
            if (size == items.Length)
            {
                var bigger = new T[size == 0 ? 4 : size * 2];
                for (var at = 0; at < size; at++) bigger[at] = items[at];

                items = bigger;
            }

            var current = walker.Current;
            items[size] = current;
            size++;
        }

        if (size == items.Length) return items;

        var exact = new T[size];
        for (var at = 0; at < size; at++) exact[at] = items[at];

        return exact;
    }

    /// <summary>Determines whether the framework reports a count for the collection of a walker.</summary>
    internal static bool Counts(IEnumerator<T> walker)
    {
        return false;
    }
}
