namespace CyutieVM.Core.Front.Collections;

/// <summary>Walks a framework dictionary's pairs as owned pairs.</summary>
internal sealed class CustomInterfacePairWalker<TKey, TValue> : ICustomEnumerator<CustomKeyValuePair<TKey, TValue>>
{
    private readonly IEnumerator<KeyValuePair<TKey, TValue>> _walker;
    private CustomKeyValuePair<TKey, TValue> _current;

    internal CustomInterfacePairWalker(IEnumerator<KeyValuePair<TKey, TValue>> walker)
    {
        _walker = walker;
        _current = default;
    }

    // Each pair is read from the framework once and every read of Current returns the same one.
    public CustomKeyValuePair<TKey, TValue> Current => _current;

    public void CurrentInto(ref CustomKeyValuePair<TKey, TValue> into)
    {
        into = _current;
    }

    public bool ReportsCount()
    {
        return false;
    }

    public bool MoveNext()
    {
        if (!_walker.MoveNext())
        {
            _current = default;
            return false;
        }

        var pair = _walker.Current;
        _current = new CustomKeyValuePair<TKey, TValue>(pair.Key, pair.Value);
        return true;
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
