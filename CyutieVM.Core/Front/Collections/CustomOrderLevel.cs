namespace CyutieVM.Core.Front.Collections;

/// <summary>One level of an ordering by a selected key.</summary>
internal sealed class CustomOrderLevel<T, TKey> : ICustomOrderLevel<T>
{
    private readonly Func<T, TKey> _keySelector;
    private readonly IComparer<TKey> _comparer;
    private readonly bool _descending;
    private TKey[] _keys;

    internal CustomOrderLevel(Func<T, TKey> keySelector, IComparer<TKey>? comparer, bool descending)
    {
        _keySelector = keySelector;
        _comparer = comparer ?? Comparer<TKey>.Default;
        _descending = descending;
        _keys = new TKey[0];
    }

    void ICustomOrderLevel<T>.Prepare(T[] items)
    {
        _keys = new TKey[items.Length];
        for (var at = 0; at < items.Length; at++) _keys[at] = _keySelector(items[at]);
    }

    // A descending level swaps the operands as the framework does. It does not negate the result.
    int ICustomOrderLevel<T>.Compare(int left, int right)
    {
        return _descending
            ? _comparer.Compare(_keys[right], _keys[left])
            : _comparer.Compare(_keys[left], _keys[right]);
    }
}
