namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the framework's read-only dictionary interface for a rebuilt dictionary with an engine owned key or
///     value.
/// </summary>
internal interface ICustomReadOnlyDictionary<TKey, TValue> : ICustomReadOnlyCollection<CustomKeyValuePair<TKey, TValue>>
{
    TValue this[TKey key] { get; }

    ICustomEnumerable<TKey> Keys { get; }

    ICustomEnumerable<TValue> Values { get; }

    bool ContainsKey(TKey key);

    bool TryGetValue(TKey key, out TValue value);
}
