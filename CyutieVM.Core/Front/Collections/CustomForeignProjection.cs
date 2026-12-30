namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the operators that select a framework typed value from each element of an engine sequence.
/// </summary>
internal static class CustomForeignProjection<T, TResult>
    where TResult : notnull
{
    private const string NoElements = "Sequence contains no elements";

    public static IEnumerable<TResult> Select(ICustomEnumerable<T> source, Func<T, TResult> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomForeignSelect<T, TResult>(source, selector);
    }

    public static IEnumerable<TResult> SelectMany(ICustomEnumerable<T> source, Func<T, IEnumerable<TResult>> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomForeignSelectMany<T, TResult>(source, selector);
    }

    public static TResult Aggregate(ICustomEnumerable<T> source, TResult seed, Func<TResult, T, TResult> func)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (func is null) throw new ArgumentNullException("func");

        var result = seed;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) result = func(result, walker.Current);
        }
        finally
        {
            walker.Dispose();
        }

        return result;
    }

    public static ICustomEnumerable<T> DistinctBy(ICustomEnumerable<T> source, Func<T, TResult> keySelector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return new CustomDistinctBy<T, TResult>(source, keySelector);
    }

    public static ICustomEnumerable<ICustomGrouping<TResult, T>> GroupBy(ICustomEnumerable<T> source,
        Func<T, TResult> keySelector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return new CustomGroupBy<T, TResult>(source, keySelector);
    }

    public static ICustomLookup<TResult, T> ToLookup(ICustomEnumerable<T> source, Func<T, TResult> keySelector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return new CustomLookup<TResult, T>(CustomGroups<TResult, T>.Gather(source, keySelector));
    }

    public static TResult Max(IEnumerable<T> source, Func<T, TResult> selector)
    {
        return Selected(source, selector, true);
    }

    public static TResult Min(IEnumerable<T> source, Func<T, TResult> selector)
    {
        return Selected(source, selector, false);
    }

    public static T MaxBy(IEnumerable<T> source, Func<T, TResult> keySelector)
    {
        return Extreme(source, keySelector, true);
    }

    public static T MinBy(IEnumerable<T> source, Func<T, TResult> keySelector)
    {
        return Extreme(source, keySelector, false);
    }

    public static Dictionary<TResult, T> ToDictionary(IEnumerable<T> source, Func<T, TResult> keySelector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return Filled(new Dictionary<TResult, T>(), source, keySelector);
    }

    public static Dictionary<TResult, T> ToDictionary(IEnumerable<T> source, Func<T, TResult> keySelector,
        IEqualityComparer<TResult>? comparer)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return Filled(new Dictionary<TResult, T>(comparer), source, keySelector);
    }

    private static Dictionary<TResult, T> Filled(Dictionary<TResult, T> dictionary, IEnumerable<T> source,
        Func<T, TResult> keySelector)
    {
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                dictionary.Add(keySelector(item), item);
            }
        }
        finally
        {
            walker.Dispose();
        }

        return dictionary;
    }

    // Types that can hold null skip nulls and return null when there is no value. Other types throw.
    private static TResult Selected(IEnumerable<T> source, Func<T, TResult> selector, bool greatest)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var comparer = Comparer<TResult>.Default;
        var walker = source.GetEnumerator();
        try
        {
            TResult value = default!;
            if (value is null)
            {
                do
                {
                    if (!walker.MoveNext()) return default!;

                    value = selector(walker.Current);
                } while (value is null);
            }
            else
            {
                if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

                value = selector(walker.Current);
            }

            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next is null) continue;

                var compared = comparer.Compare(next, value);
                if (greatest ? compared > 0 : compared < 0) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    // Skips null keys and returns the first element with the greatest or least key.
    private static T Extreme(IEnumerable<T> source, Func<T, TResult> keySelector, bool greatest)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        var comparer = Comparer<TResult>.Default;
        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = walker.Current;
            var key = keySelector(value);
            while (key is null)
            {
                if (!walker.MoveNext()) return value;

                value = walker.Current;
                key = keySelector(value);
            }

            while (walker.MoveNext())
            {
                var next = walker.Current;
                var nextKey = keySelector(next);
                if (nextKey is null) continue;

                var compared = comparer.Compare(nextKey, key);
                if (greatest ? compared > 0 : compared < 0)
                {
                    key = nextKey;
                    value = next;
                }
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }
}
