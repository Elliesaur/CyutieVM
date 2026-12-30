using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>Provides one value per class for a masking form to build its relation over.</summary>
internal sealed class DerivedWords
{
    /// <summary>The number of bits that index the stored keys.</summary>
    public const int StoredKeyBits = 13;

    public const int StoredKeys = 1 << StoredKeyBits;

    private const ulong IndexSpread = 0xA60D262E5B7994C1UL;

    private const ulong KeyingSpread = 0x887F2199B877FE25UL;

    private const ulong FirstFinish = 0x91F4B8E86A22EC7BUL;

    private const ulong SecondFinish = 0xE1D271E2ED999819UL;

    private const string InitKeysRoutine = "storedKeysLaid";

    private const string InitKeysGuard = "storedKeysLayOnce";

    private const string InitKeysCount = "storedKeysLaying";

    private readonly ApiState? _values;
    private readonly ApiState? _carried;
    private readonly IReadOnlyList<ApiState>? _keys;
    private readonly ApiMethod? _replacement;
    private readonly long _origin;

    private DerivedWords(
        ApiState? held,
        ApiState? carried,
        IReadOnlyList<ApiState>? keys,
        ApiMethod? standIn,
        long origin = 0)
    {
        _values = held;
        _carried = carried;
        _keys = keys;
        _replacement = standIn;
        _origin = origin;
    }

    /// <summary>Gets the run that contains the values. A stand-in has none.</summary>
    public ApiState State =>
        _values ?? throw new EmissionException("A stand-in for the derived values has no run.");

    /// <summary>Gets the run of stored keys followed by the location that each key is copied to.</summary>
    public IReadOnlyList<ApiState> Stored => _carried is not null && _keys is not null ? [_carried, .. _keys] : [];

    /// <summary>
    ///     Declares the run with one value per class and storage. Also declares the keys if sites relate.
    /// </summary>
    public static DerivedWords Declare(IEngineTarget target, int storages = 1)
    {
        var held = target.DeclareExtent(
            MaskingSites.DerivedRun, MaskingSites.Word, RelationStorages.Slots * Math.Max(1, storages));

        // Only the CLR keeps the keys in their own run. Other engines would need a guard on every entry to write it.
        // They compute each key where it is used.
        if (!target.RunByClr) return new DerivedWords(held, null, null, null);

        return new DerivedWords(
            held,
            target.DeclareClaimedRun(MaskingSites.StoredLocation, MaskingSites.Word, StoredKeys),
            [
                .. Enumerable.Range(0, StoredKeys)
                    .Select(index => target.DeclareSetOnce(MaskingSites.StoredLocation + index, MaskingSites.Word))
            ],
            null);
    }

    public static DerivedWords FromRuns(ApiState held, IReadOnlyList<ApiState> carried)
    {
        if (carried.Count == 0) return new DerivedWords(held, null, null, null);
        if (carried.Count != StoredKeys + 1)
            throw new EmissionException(
                $"Expected the key run and {StoredKeys} copies of it but found {carried.Count} locations.");

        return new DerivedWords(held, carried[0], [.. carried.Skip(1)], null);
    }

    /// <summary>Returns the values of one storage. Storages follow each other in the run.</summary>
    public DerivedWords At(int storage)
    {
        return new DerivedWords(_values, _carried, _keys, _replacement, (long)storage * RelationStorages.Slots);
    }

    public MeaningValue Of(IEngineTarget target, long domain, MeaningValue ordinal, MeaningValue slot)
    {
        if (_values is not null)
            return target.Read(
                _values,
                _origin == 0
                    ? slot
                    : target.Compute(
                        MeaningEffect.Add, MaskingSites.Word, [slot, target.Constant(MaskingSites.Word, _origin)]));

        return target.Call(
                   _replacement ?? throw new EmissionException("These derived values have neither a run nor a routine."),
                   [target.Constant(MaskingSites.Word, domain), ordinal])
               ?? throw new EmissionException("The derivation call returned no value.");
    }

    public MeaningValue WriteKey(
        IEngineTarget target, IMaskingForm form, FormParameters parameters, MeaningValue index)
    {
        if (_keys is not null && index.Lifetime is LifetimeClass.Constant) return target.Read(_keys[(int)index.Bits]);
        if (_carried is not null) return target.Read(_carried, index);

        var keying = Keying(target, form, parameters);

        return Mixed(target, keying, Spread(target, keying), index);
    }

    /// <summary>Writes the routine that initializes every stored key and the guard that runs it once.</summary>
    public (ApiMethod Initializes, ApiState Guard) WriteStoredKeys(
        IEngineTarget target, IMaskingForm form, FormParameters parameters)
    {
        var table = _carried ?? throw new EmissionException("A stand-in for the derived values has no keys.");
        var keys = _keys ?? throw new EmissionException("A stand-in for the derived values has no keys.");
        var guard = target.DeclareState(InitKeysGuard, MaskingSites.Word);
        var count = target.DeclareState(InitKeysCount, MaskingSites.Word);
        var initializes = target.DeclareRoutine(InitKeysRoutine, null, []);
        target.Begin(initializes);
        var keying = Keying(target, form, parameters);
        var spread = Spread(target, keying);
        target.Write(count, target.Constant(MaskingSites.Word, 0));

        var next = target.Label();
        target.Mark(next);
        var at = target.Read(count);
        target.Write(table, Mixed(target, keying, spread, at), at);
        var after = target.Compute(MeaningEffect.Add, MaskingSites.Word, [at, target.Constant(MaskingSites.Word, 1)]);
        target.Write(count, after);
        target.GoToWhen(
            target.Compare(MeaningRelation.Less, after, target.Constant(MaskingSites.Word, StoredKeys)), true, next);

        for (var index = 0; index < StoredKeys; index++)
            target.Write(keys[index], target.Read(table, target.Constant(MaskingSites.Word, index)));

        target.Return(null);
        target.End();

        return (initializes, guard);
    }

    private static MeaningValue Spread(IEngineTarget target, MeaningValue keying)
    {
        return target.Compute(
            MeaningEffect.Multiply,
            MaskingSites.Word,
            [keying, target.Constant(MaskingSites.Word, unchecked((long)KeyingSpread))]);
    }

    private static MeaningValue Mixed(IEngineTarget target, MeaningValue keying, MeaningValue spread, MeaningValue index)
    {
        var turned = target.Compute(
            MeaningEffect.Xor,
            MaskingSites.Word,
            [
                keying,
                target.Compute(
                    MeaningEffect.Multiply,
                    MaskingSites.Word,
                    [index, target.Constant(MaskingSites.Word, unchecked((long)IndexSpread))])
            ]);

        return Finished(
            target, target.Compute(MeaningEffect.Add, MaskingSites.Word, [Finished(target, turned), spread]));
    }

    private static MeaningValue Finished(IEngineTarget target, MeaningValue word)
    {
        var first = target.Compute(
            MeaningEffect.Multiply,
            MaskingSites.Word,
            [FoldHighBits(target, word, 32), target.Constant(MaskingSites.Word, unchecked((long)FirstFinish))]);

        var second = target.Compute(
            MeaningEffect.Multiply,
            MaskingSites.Word,
            [FoldHighBits(target, first, 29), target.Constant(MaskingSites.Word, unchecked((long)SecondFinish))]);

        return FoldHighBits(target, second, 32);
    }

    private static MeaningValue FoldHighBits(IEngineTarget target, MeaningValue word, int count)
    {
        return target.Compute(
            MeaningEffect.Xor,
            MaskingSites.Word,
            [
                word,
                target.Compute(
                    MeaningEffect.ShiftRight, MaskingSites.Word, [word, target.Constant(MaskingSites.Word, count)])
            ]);
    }

    public IReadOnlyList<MeaningValue> Hoisted(
        IEngineTarget target, IMaskingForm form, FormParameters parameters, IReadOnlyList<int> indexes)
    {
        if (_values is not null)
            return
            [
                .. indexes.Select(index => target.Read(
                    _values, target.Constant(MaskingSites.Word, RelationStorages.HoistedAt + index + _origin)))
            ];

        var stand = _replacement ?? throw new EmissionException("These derived values have neither a run nor a routine.");
        Dictionary<long, MeaningValue> byOrdinal = [];
        List<MeaningValue> requested = [];
        foreach (var (_, ordinal) in form.GetRelationValues(parameters))
        {
            if (!byOrdinal.TryGetValue(ordinal, out var word))
            {
                word = target.Call(
                           stand,
                           [
                               target.Constant(MaskingSites.Word, parameters.Number(MaskingSites.DerivationDomain)),
                               target.Constant(MaskingSites.Word, ordinal)
                           ])
                       ?? throw new EmissionException("The derivation call returned no value.");
                byOrdinal[ordinal] = word;
            }

            requested.Add(word);
        }

        var hoisted = form.WriteHoisted(target, requested, parameters);

        return [.. indexes.Select(index => hoisted[index])];
    }

    public void Fill(
        IEngineTarget target, ApiMethod derives, IMaskingForm form, FormParameters parameters, MeaningValue? run = null)
    {
        var domain = parameters.Number(MaskingSites.DerivationDomain);
        IReadOnlyList<long> keyed = run is null ? [] : form.RunKeyedSlots(parameters);
        List<MeaningValue> requested = [];
        foreach (var (slot, ordinal) in form.GetRelationValues(parameters))
        {
            var derived = target.Call(
                              derives,
                              [
                                  target.Constant(MaskingSites.Word, domain),
                                  target.Constant(MaskingSites.Word, ordinal)
                              ])
                          ?? throw new EmissionException("The derivation call returned no value.");

            if (run is not null && keyed.Contains(slot)) derived = Folded(target, derived, run, slot);

            target.Write(State, derived, target.Constant(MaskingSites.Word, slot + _origin));
            requested.Add(derived);
        }

        var hoisted = form.WriteHoisted(target, requested, parameters);
        if (hoisted.Count != form.Hoists(parameters)
            || RelationStorages.HoistedAt + hoisted.Count > RelationStorages.Slots)
            throw new EmissionException(
                $"The form hoists {hoisted.Count} values but declares {form.Hoists(parameters)} and a storage has room "
                + $"for {RelationStorages.Slots - RelationStorages.HoistedAt}.");

        for (var at = 0; at < hoisted.Count; at++)
            target.Write(
                State,
                hoisted[at],
                target.Constant(MaskingSites.Word, RelationStorages.HoistedAt + at + _origin));
    }

    private MeaningValue Keying(IEngineTarget target, IMaskingForm form, FormParameters parameters)
    {
        var asks = form.GetRelationValues(parameters);
        if (asks.Count == 0)
            throw new EmissionException("The masking form derives no values and no key can be chosen.");

        var run = form.RunKeyedSlots(parameters);
        var (slot, ordinal) = asks.FirstOrDefault(ask => run.Contains(ask.Slot), asks[0]);

        return Of(
            target,
            parameters.Number(MaskingSites.DerivationDomain),
            target.Constant(MaskingSites.Word, ordinal),
            target.Constant(MaskingSites.Word, slot));
    }

    private MeaningValue Folded(IEngineTarget target, MeaningValue derived, MeaningValue run, long slot)
    {
        var spread = unchecked((long)((((ulong)(slot + _origin) << 1) | 1UL) * 0x8E29058EA597D0DDUL)) | 1L;

        return target.Compute(
            MeaningEffect.Xor,
            MaskingSites.Word,
            [derived, target.Compute(MeaningEffect.Multiply, MaskingSites.Word, [run, target.Constant(MaskingSites.Word, spread)])]);
    }
}
