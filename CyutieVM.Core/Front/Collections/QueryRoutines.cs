namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the query operators that the owned sequences do not implement in every form.</summary>
internal static class QueryRoutines
{
    public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(
        IEnumerable<TSource> source, Func<TSource, IEnumerable<TCollection>> collectionSelector,
        Func<TSource, TCollection, TResult> resultSelector)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (collectionSelector is null) throw new ArgumentNullException(nameof(collectionSelector));
        if (resultSelector is null) throw new ArgumentNullException(nameof(resultSelector));

        return Pairs(source, collectionSelector, resultSelector);
    }

    public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(
        IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TCollection>> collectionSelector,
        Func<TSource, TCollection, TResult> resultSelector)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (collectionSelector is null) throw new ArgumentNullException(nameof(collectionSelector));
        if (resultSelector is null) throw new ArgumentNullException(nameof(resultSelector));

        return IndexedPairs(source, collectionSelector, resultSelector);
    }

    // As in the framework the arguments are checked at once and the pairs are walked lazily.
    private static IEnumerable<TResult> Pairs<TSource, TCollection, TResult>(
        IEnumerable<TSource> source, Func<TSource, IEnumerable<TCollection>> collectionSelector,
        Func<TSource, TCollection, TResult> resultSelector)
    {
        foreach (var item in source)
        foreach (var inner in collectionSelector(item))
            yield return resultSelector(item, inner);
    }

    private static IEnumerable<TResult> IndexedPairs<TSource, TCollection, TResult>(
        IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TCollection>> collectionSelector,
        Func<TSource, TCollection, TResult> resultSelector)
    {
        var index = -1;
        foreach (var item in source)
        foreach (var inner in collectionSelector(item, checked(++index)))
            yield return resultSelector(item, inner);
    }
}
