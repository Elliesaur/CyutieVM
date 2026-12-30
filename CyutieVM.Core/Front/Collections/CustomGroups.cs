namespace CyutieVM.Core.Front.Collections;

/// <summary>Groups elements by key in the order the keys first appear.</summary>
internal sealed class CustomGroups<TKey, T>
    where TKey : notnull
{
    private readonly Dictionary<TKey, int> _order = new();
    private readonly List<CustomGrouping<TKey, T>> _groups = new();
    private int _nullGroup = -1;

    internal CustomGroups()
    {
    }

    public int Count => _groups.Count;

    internal static CustomGroups<TKey, T> Gather(ICustomEnumerable<T> source, Func<T, TKey> keySelector)
    {
        var gathered = new CustomGroups<TKey, T>();
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                gathered.Add(keySelector(item), item);
            }
        }
        finally
        {
            walker.Dispose();
        }

        return gathered;
    }

    internal void Add(TKey key, T element)
    {
        var known = IndexOf(key);
        if (known < 0)
        {
            known = _groups.Count;
            _groups.Add(new CustomGrouping<TKey, T>(key));
            if (key is null) _nullGroup = known;
            else _order.Add(key, known);
        }

        _groups[known].Add(element);
    }

    internal ICustomGrouping<TKey, T>[] All()
    {
        var all = new ICustomGrouping<TKey, T>[_groups.Count];
        for (var at = 0; at < all.Length; at++) all[at] = _groups[at];

        return all;
    }

    internal ICustomGrouping<TKey, T>? Find(TKey key)
    {
        var known = IndexOf(key);

        return known < 0 ? null : _groups[known];
    }

    // A dictionary takes no null key and the null group is kept apart. The key is checked and then read because the
    // engine passes the host no address.
    private int IndexOf(TKey key)
    {
        if (key is null) return _nullGroup;

        return _order.ContainsKey(key) ? _order[key] : -1;
    }
}
