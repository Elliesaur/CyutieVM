namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces GroupBy over a program struct by a framework typed key. Groups are gathered when walked and keep the
///     order their keys first appear in.
/// </summary>
internal sealed class CustomGroupBy<T, TKey> : ICustomEnumerable<ICustomGrouping<TKey, T>>
    where TKey : notnull
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, TKey> _keySelector;

    internal CustomGroupBy(ICustomEnumerable<T> source, Func<T, TKey> keySelector)
    {
        _source = source;
        _keySelector = keySelector;
    }

    ICustomEnumerator<ICustomGrouping<TKey, T>> ICustomEnumerable<ICustomGrouping<TKey, T>>.GetEnumerator()
    {
        var groups = CustomGroups<TKey, T>.Gather(_source, _keySelector);

        return new CustomArrayWalker<ICustomGrouping<TKey, T>>(groups.All());
    }
}
