using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>A dictionary of the pass's sources that records every lookup one compile makes.</summary>
internal sealed class ReadDictionary<TKey, TValue> : IReadOnlyDictionary<TKey, TValue>
    where TKey : notnull
{
    private readonly CompileReads _reads;
    private readonly Func<PassSources, IReadOnlyDictionary<TKey, TValue>> _source;
    private readonly Func<TValue, string> _toText;

    public ReadDictionary(
        CompileReads reads, Func<PassSources, IReadOnlyDictionary<TKey, TValue>> source, Func<TValue, string> written)
    {
        _reads = reads;
        _source = source;
        _toText = written;
    }

    public int Count => _reads.Read(sources => _source(sources).Count);

    public IEnumerable<TKey> Keys => Whole().Keys;

    public IEnumerable<TValue> Values => Whole().Values;

    public TValue this[TKey key] =>
        TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"No entry holds {key}.");

    public bool ContainsKey(TKey key)
    {
        return _reads.Read(sources => _source(sources).ContainsKey(key));
    }

    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        var (found, held) = _reads.Read(
            sources => _source(sources).TryGetValue(key, out var one) ? (true, one) : (false, default(TValue)),
            pair => pair.Item1 ? "found " + _toText(pair.Item2!) : "absent");
        value = held;

        return found;
    }

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        return Whole().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private IReadOnlyDictionary<TKey, TValue> Whole()
    {
        return _reads.Read(_source, whole => Canonical.OfCached(whole));
    }
}
