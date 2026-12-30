namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the framework's dictionary interface for a rebuilt dictionary with an engine owned key or value.
/// </summary>
internal interface ICustomDictionary<TKey, TValue> : ICustomCollection<CustomKeyValuePair<TKey, TValue>>
{
    TValue this[TKey key] { get; set; }

    ICustomCollection<TKey> Keys { get; }

    ICustomCollection<TValue> Values { get; }

    void Add(TKey key, TValue value);

    bool ContainsKey(TKey key);

    bool Remove(TKey key);

    bool TryGetValue(TKey key, out TValue value);
}
