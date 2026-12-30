namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces dictionary extensions where a key or a value is an engine struct. The owned dictionary does not
///     implement the framework's interface.
/// </summary>
// Each routine is cloned alone and must not call another.
internal static class DictionaryRoutines
{
    public static TValue? GetValueOrDefault<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> dictionary, TKey key)
    {
        if (dictionary is null) throw new ArgumentNullException(nameof(dictionary));

        return dictionary.TryGetValue(key, out var value) ? value : default;
    }

    public static TValue GetValueOrDefault<TKey, TValue>(
        IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue defaultValue)
    {
        if (dictionary is null) throw new ArgumentNullException(nameof(dictionary));

        return dictionary.TryGetValue(key, out var value) ? value : defaultValue;
    }
}
