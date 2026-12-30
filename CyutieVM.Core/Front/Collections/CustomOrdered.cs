namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces an ordered sequence over a program struct. Each walk reads and sorts the source again and the sort is
///     stable.
/// </summary>
internal sealed class CustomOrdered<T> : ICustomOrderedEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly ICustomOrderLevel<T>[] _levels;

    internal CustomOrdered(ICustomEnumerable<T> source, ICustomOrderLevel<T>[] levels)
    {
        _source = source;
        _levels = levels;
    }

    ICustomOrderedEnumerable<T> ICustomOrderedEnumerable<T>.Then(ICustomOrderLevel<T> level)
    {
        var levels = new ICustomOrderLevel<T>[_levels.Length + 1];
        for (var at = 0; at < _levels.Length; at++) levels[at] = _levels[at];
        levels[_levels.Length] = level;

        return new CustomOrdered<T>(_source, levels);
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        var items = Read();
        foreach (var level in _levels) level.Prepare(items);

        var order = new int[items.Length];
        for (var at = 0; at < order.Length; at++) order[at] = at;
        Sort(order, new int[order.Length], 0, order.Length);

        var sorted = new T[items.Length];
        for (var at = 0; at < sorted.Length; at++) sorted[at] = items[order[at]];

        return new CustomArrayWalker<T>(sorted);
    }

    private T[] Read()
    {
        var list = new List<T>();
        var walker = _source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) list.Add(walker.Current);
        }
        finally
        {
            walker.Dispose();
        }

        return list.ToArray();
    }

    // A stable merge sort of positions. The source order breaks every tie the levels leave.
    private void Sort(int[] order, int[] scratch, int start, int end)
    {
        if (end - start < 2) return;

        var middle = start + ((end - start) / 2);
        Sort(order, scratch, start, middle);
        Sort(order, scratch, middle, end);

        int left = start, right = middle, written = start;
        while (left < middle && right < end)
            scratch[written++] = Compare(order[right], order[left]) < 0 ? order[right++] : order[left++];
        while (left < middle) scratch[written++] = order[left++];
        while (right < end) scratch[written++] = order[right++];

        for (var at = start; at < end; at++) order[at] = scratch[at];
    }

    private int Compare(int left, int right)
    {
        foreach (var level in _levels)
        {
            var compared = level.Compare(left, right);
            if (compared != 0) return compared;
        }

        return left - right;
    }
}
