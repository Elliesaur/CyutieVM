namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's ordering operators over a sequence of a struct the program declares.</summary>
internal static class CustomOrdering<T, TKey>
{
    public static ICustomOrderedEnumerable<T> OrderBy(ICustomEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return Ordered(source, keySelector, null, false);
    }

    public static ICustomOrderedEnumerable<T> OrderBy(
        ICustomEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey>? comparer)
    {
        return Ordered(source, keySelector, comparer, false);
    }

    public static ICustomOrderedEnumerable<T> OrderByDescending(ICustomEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return Ordered(source, keySelector, null, true);
    }

    public static ICustomOrderedEnumerable<T> OrderByDescending(
        ICustomEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey>? comparer)
    {
        return Ordered(source, keySelector, comparer, true);
    }

    public static ICustomOrderedEnumerable<T> ThenBy(ICustomOrderedEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return Then(source, keySelector, null, false);
    }

    public static ICustomOrderedEnumerable<T> ThenBy(
        ICustomOrderedEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey>? comparer)
    {
        return Then(source, keySelector, comparer, false);
    }

    public static ICustomOrderedEnumerable<T> ThenByDescending(
        ICustomOrderedEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return Then(source, keySelector, null, true);
    }

    public static ICustomOrderedEnumerable<T> ThenByDescending(
        ICustomOrderedEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey>? comparer)
    {
        return Then(source, keySelector, comparer, true);
    }

    private static ICustomOrderedEnumerable<T> Ordered(
        ICustomEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey>? comparer, bool descending)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return new CustomOrdered<T>(source, [new CustomOrderLevel<T, TKey>(keySelector, comparer, descending)]);
    }

    private static ICustomOrderedEnumerable<T> Then(
        ICustomOrderedEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey>? comparer, bool descending)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (keySelector is null) throw new ArgumentNullException("keySelector");

        return source.Then(new CustomOrderLevel<T, TKey>(keySelector, comparer, descending));
    }
}
