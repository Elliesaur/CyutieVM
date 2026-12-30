using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace CyutieVM.Core.Compile.Scheduling;

internal sealed class FirstRequestedNumbering<TKey, TValue>
    where TKey : notnull
{
    private readonly Dictionary<TKey, int> _positions = [];
    private readonly List<TKey> _keys = [];
    private readonly List<TValue> _values = [];
    private readonly List<ResultRecord>? _results;
    private readonly FirstRequestedNumbering<TKey, TValue>? _read;
    private readonly int _seen;
    private int _readThrough = -1;

    public FirstRequestedNumbering(int first, int held = int.MaxValue)
    {
        if (held < 0) throw new ArgumentOutOfRangeException(nameof(held), held, "The capacity of a numbering cannot be negative.");

        First = first;
        Capacity = held;
        Values = new ValueRun(this);
        ByNumber = new NumberedValues(this);
    }

    private FirstRequestedNumbering(FirstRequestedNumbering<TKey, TValue> read, bool recordsResults)
    {
        _read = read;
        _seen = read.Count;
        _results = recordsResults ? [] : null;
        First = read.First;
        Capacity = read.Capacity;
        Values = new ValueRun(this);
        ByNumber = new NumberedValues(this);
    }

    public int First { get; }

    public int Capacity { get; }

    public int Count => _seen + _keys.Count;

    public IReadOnlyList<TValue> Values { get; }

    public IReadOnlyDictionary<int, TValue> ByNumber { get; }

    public int? NumberOf(TKey key, TValue value)
    {
        var number = PositionOf(key) is { } position ? First + position : Add(key, value);
        _results?.Add(new ResultRecord(ResultKind.Numbered, key, value, number, true));

        return number;
    }

    public bool TryValueAt(int number, [MaybeNullWhen(false)] out TValue value)
    {
        var position = number - First;
        var found = position >= 0 && position < Count;
        value = found ? ValueAt(position) : default;
        _results?.Add(new ResultRecord(ResultKind.Valued, default, value, number, found));

        return found;
    }

    /// <summary>Creates a recording view of this numbering for one method's compile.</summary>
    public FirstRequestedNumbering<TKey, TValue> Reading()
    {
        Current();

        return new FirstRequestedNumbering<TKey, TValue>(this, true);
    }

    public FirstRequestedNumbering<TKey, TValue> Copy()
    {
        var copy = new FirstRequestedNumbering<TKey, TValue>(First, Capacity);
        for (var position = 0; position < Count; position++) copy.Add(KeyAt(position), ValueAt(position));

        return copy;
    }

    public IReadOnlyList<(TKey Key, TValue Value)> RequestedPairs()
    {
        if (_results is null)
            throw new InvalidOperationException("Only a reading records its requests.");

        List<(TKey, TValue)> requested = [];
        foreach (var record in _results)
            if (record.Kind == ResultKind.Numbered)
                requested.Add((record.Key!, record.Value!));

        return requested;
    }

    /// <summary>Returns <c>null</c> if a request of the view gets a different result here.</summary>
    public FirstRequestedNumbering<TKey, TValue>? Agreeing(
        FirstRequestedNumbering<TKey, TValue> reading, Func<TValue, TValue, bool> alike)
    {
        if (reading._results is null)
            throw new InvalidOperationException("Only a reading's recorded results can be replayed on a numbering.");

        Current();

        var again = new FirstRequestedNumbering<TKey, TValue>(this, false);
        foreach (var record in reading._results)
            if (!Matches(again, record, alike))
                return null;

        for (var position = 0; position <= reading._readThrough; position++)
            if (position >= again.Count || !alike(again.ValueAt(position), reading.ValueAt(position)))
                return null;

        return again;
    }

    public string Replays()
    {
        if (_results is null)
            throw new InvalidOperationException("Only a reading keeps the results it returned.");

        return Canonical.Of(_results) + "|" + _readThrough.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public bool Begins(FirstRequestedNumbering<TKey, TValue> longer)
    {
        if (longer.Count < Count) return false;

        for (var position = 0; position < Count; position++)
            if (!EqualityComparer<TKey>.Default.Equals(KeyAt(position), longer.KeyAt(position)))
                return false;

        return true;
    }

    public void Append(FirstRequestedNumbering<TKey, TValue> agreed)
    {
        if (!ReferenceEquals(agreed._read, this) || agreed._seen != Count)
            throw new InvalidOperationException(
                "A reading is taken in only by the numbering it read and only before that numbering changes.");

        for (var own = 0; own < agreed._keys.Count; own++) Add(agreed._keys[own], agreed._values[own]);
    }

    private static bool Matches(
        FirstRequestedNumbering<TKey, TValue> again, ResultRecord record, Func<TValue, TValue, bool> alike)
    {
        switch (record.Kind)
        {
            case ResultKind.Numbered:
                return again.NumberOf(record.Key!, record.Value!) == record.Number;
            case ResultKind.Valued:
                var found = again.TryValueAt(record.Number!.Value, out var value);
                return found == record.Found && (!found || alike(value!, record.Value!));
            default:
                return again.Count == record.Number;
        }
    }

    private void Current()
    {
        if (_read is not null)
            throw new InvalidOperationException(
                "A reading is used by one compile and checked against the numbering it read. Nothing else can read "
                + "it.");
    }

    private int? PositionOf(TKey key)
    {
        if (_read is not null && _read._positions.TryGetValue(key, out var held) && held < _seen) return held;

        return _positions.TryGetValue(key, out var own) ? _seen + own : null;
    }

    private int? Add(TKey key, TValue value)
    {
        if (Count >= Capacity) return null;

        _positions[key] = _keys.Count;
        _keys.Add(key);
        _values.Add(value);

        return First + Count - 1;
    }

    private TKey KeyAt(int position)
    {
        return position < _seen ? _read!._keys[position] : _keys[position - _seen];
    }

    private TValue ValueAt(int position)
    {
        return position < _seen ? _read!._values[position] : _values[position - _seen];
    }

    private TValue ReadValue(int position)
    {
        if (position < 0 || position >= Count) throw new ArgumentOutOfRangeException(nameof(position));

        if (_results is not null && position > _readThrough) _readThrough = position;

        return ValueAt(position);
    }

    private int CountValues()
    {
        _results?.Add(new ResultRecord(ResultKind.Counted, default, default, Count, true));

        return Count;
    }

    private enum ResultKind
    {
        Numbered,
        Valued,
        Counted
    }

    private readonly record struct ResultRecord(ResultKind Kind, TKey? Key, TValue? Value, int? Number, bool Found);

    private sealed class NumberedValues : IReadOnlyDictionary<int, TValue>
    {
        private readonly FirstRequestedNumbering<TKey, TValue> _numbering;

        public NumberedValues(FirstRequestedNumbering<TKey, TValue> numbering)
        {
            _numbering = numbering;
        }

        public int Count => _numbering.CountValues();

        public IEnumerable<int> Keys => Enumerable.Range(_numbering.First, Count);

        public IEnumerable<TValue> Values => _numbering.Values;

        public TValue this[int key] =>
            TryGetValue(key, out var value)
                ? value
                : throw new KeyNotFoundException($"No key of this numbering holds the number {key}.");

        public bool ContainsKey(int key)
        {
            return _numbering.TryValueAt(key, out _);
        }

        public bool TryGetValue(int key, [MaybeNullWhen(false)] out TValue value)
        {
            return _numbering.TryValueAt(key, out value);
        }

        public IEnumerator<KeyValuePair<int, TValue>> GetEnumerator()
        {
            var count = Count;
            for (var position = 0; position < count; position++)
                yield return new KeyValuePair<int, TValue>(_numbering.First + position, _numbering.ReadValue(position));
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class ValueRun : IReadOnlyList<TValue>
    {
        private readonly FirstRequestedNumbering<TKey, TValue> _numbering;

        public ValueRun(FirstRequestedNumbering<TKey, TValue> numbering)
        {
            _numbering = numbering;
        }

        public int Count => _numbering.CountValues();

        public TValue this[int index] => _numbering.ReadValue(index);

        public IEnumerator<TValue> GetEnumerator()
        {
            var count = Count;
            for (var position = 0; position < count; position++) yield return this[position];
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
