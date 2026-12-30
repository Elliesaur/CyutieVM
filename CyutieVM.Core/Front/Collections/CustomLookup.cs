namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces a lookup of program structs. Groups are gathered when it is made and a missing key gives an empty
///     sequence.
/// </summary>
internal sealed class CustomLookup<TKey, T> : ICustomLookup<TKey, T>
    where TKey : notnull
{
    private readonly CustomGroups<TKey, T> _groups;

    internal CustomLookup(CustomGroups<TKey, T> groups)
    {
        _groups = groups;
    }

    public int Count => _groups.Count;

    public ICustomEnumerable<T> this[TKey key]
    {
        get
        {
            if (_groups.Find(key) is { } found) return found;

            // Typing each return as a group lets the rebuild prove that both are engine sequences.
            ICustomGrouping<TKey, T> empty = new CustomGrouping<TKey, T>(key);

            return empty;
        }
    }

    public bool Contains(TKey key)
    {
        return _groups.Find(key) is not null;
    }

    ICustomEnumerator<ICustomGrouping<TKey, T>> ICustomEnumerable<ICustomGrouping<TKey, T>>.GetEnumerator()
    {
        return new CustomArrayWalker<ICustomGrouping<TKey, T>>(_groups.All());
    }
}
