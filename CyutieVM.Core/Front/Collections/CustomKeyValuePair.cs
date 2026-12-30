namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's key and value pair where either is a struct the program declares.</summary>
internal readonly struct CustomKeyValuePair<TKey, TValue>
{
    private readonly TKey _key;
    private readonly TValue _value;

    public CustomKeyValuePair(TKey key, TValue value)
    {
        _key = key;
        _value = value;
    }

    public TKey Key => _key;

    public TValue Value => _value;

    public void Deconstruct(out TKey key, out TValue value)
    {
        key = _key;
        value = _value;
    }
}
