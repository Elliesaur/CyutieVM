namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the operators that take three type arguments.</summary>
internal static class CustomKeyedProjection<T, TKey, TElement>
    where TKey : notnull
{
    // For Zip TKey is the second element type and TElement is the result type.
    public static IEnumerable<TElement> Zip(ICustomEnumerable<T> first, ICustomEnumerable<TKey> second,
        Func<T, TKey, TElement> resultSelector)
    {
        if (first is null) throw new ArgumentNullException("first");
        if (second is null) throw new ArgumentNullException("second");
        if (resultSelector is null) throw new ArgumentNullException("resultSelector");

        return new CustomForeignZip<T, TKey, TElement>(first, second, resultSelector);
    }

    public static Dictionary<TKey, TElement> ToDictionary(IEnumerable<T> source, Func<T, TKey> keySelector,
        Func<T, TElement> elementSelector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");
        if (elementSelector is null) throw new ArgumentNullException("elementSelector");

        var dictionary = new Dictionary<TKey, TElement>();
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                dictionary.Add(keySelector(item), elementSelector(item));
            }
        }
        finally
        {
            walker.Dispose();
        }

        return dictionary;
    }

    public static ICustomLookup<TKey, TElement> ToLookup(ICustomEnumerable<T> source, Func<T, TKey> keySelector,
        Func<T, TElement> elementSelector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");
        if (elementSelector is null) throw new ArgumentNullException("elementSelector");

        var groups = new CustomGroups<TKey, TElement>();
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                groups.Add(keySelector(item), elementSelector(item));
            }
        }
        finally
        {
            walker.Dispose();
        }

        return new CustomLookup<TKey, TElement>(groups);
    }
}
