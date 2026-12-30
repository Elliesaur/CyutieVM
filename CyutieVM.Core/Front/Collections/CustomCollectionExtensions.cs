namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's dictionary extensions over a dictionary the engine owns.</summary>
internal static class CustomCollectionExtensions<TKey, TValue>
{
    public static TValue GetValueOrDefault(ICustomReadOnlyDictionary<TKey, TValue> dictionary, TKey key)
    {
        return GetValueOrDefault(dictionary, key, default!);
    }

    public static TValue GetValueOrDefault(
        ICustomReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue defaultValue)
    {
        if (dictionary is null) throw new ArgumentNullException("dictionary");

        return dictionary.TryGetValue(key, out var value) ? value : defaultValue;
    }

    public static bool TryAdd(ICustomDictionary<TKey, TValue> dictionary, TKey key, TValue value)
    {
        if (dictionary is null) throw new ArgumentNullException("dictionary");
        if (dictionary.ContainsKey(key)) return false;

        dictionary.Add(key, value);

        return true;
    }

    public static bool Remove(ICustomDictionary<TKey, TValue> dictionary, TKey key, out TValue value)
    {
        if (dictionary is null) throw new ArgumentNullException("dictionary");

        if (dictionary.TryGetValue(key, out value)) return dictionary.Remove(key);

        value = default!;

        return false;
    }
}
