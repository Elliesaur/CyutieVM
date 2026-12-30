namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the operators that select a program struct from each element of a sequence of program structs.
/// </summary>
internal static class CustomProjection<T, TResult>
    where TResult : notnull
{
    public static ICustomEnumerable<TResult> Select(ICustomEnumerable<T> source, Func<T, TResult> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomSelect<T, TResult>(source, selector);
    }

    public static ICustomEnumerable<TResult> Select(ICustomEnumerable<T> source, Func<T, int, TResult> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomIndexedSelect<T, TResult>(source, selector);
    }

    public static ICustomEnumerable<TResult> SelectMany(
        ICustomEnumerable<T> source, Func<T, ICustomEnumerable<TResult>> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomSelectMany<T, TResult>(source, selector);
    }

    public static ICustomEnumerable<TResult> SelectMany(
        ICustomEnumerable<T> source, Func<T, int, ICustomEnumerable<TResult>> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomIndexedSelectMany<T, TResult>(source, selector);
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
}
