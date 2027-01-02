using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Writes a compile-time value into a location in the form the location stores it.</summary>
internal sealed class HostWords
{
    private readonly FormDescription _description;
    private readonly IReadOnlyList<ApiState> _values;
    private readonly IStoreForm _store;
    private readonly IMaskingForm _relation;
    private readonly SeedWords _words;
    private readonly FormParameters _parameters;
    private readonly FormParameters _storeParameters;
    private readonly Dictionary<LifetimeClass, int> _storageOfClass = [];
    private readonly Dictionary<int, FormParameters> _storages = [];

    private readonly RunRepaint? _repaint;

    public HostWords(
        FormDescription description, IReadOnlyList<ApiState> held, SeedWords words, RunRepaint? repaint = null)
    {
        _repaint = repaint;
        _description = description;
        _values = held is { Count: > 0 }
            ? held
            : throw new ArgumentException("The array to write into must not be empty.", nameof(held));
        _words = words;
        _store = FormCatalog.StoreOf(description, "the engine");
        _relation = MaskingSites.MaskingOf(description);
        _parameters = description.Of(Requirement.Masking).Parameters;
        _storeParameters = description.Of(Requirement.Store).Parameters;
    }

    public static HostWords Over(
        FormDescription description, IReadOnlyList<ApiState> held, ulong seed, RunRepaint repaint)
    {
        return new HostWords(description, held, SeedWords.Recovered(description, seed), repaint);
    }

    /// <summary>Determines whether a run of one target keys a class.</summary>
    public bool RunKeys(IEngineTarget target, LifetimeClass lifetime)
    {
        return target.IsRunKeyed && _relation.RunKeys(lifetime, _parameters);
    }

    /// <summary>Writes one value into a location in the form the location stores it.</summary>
    public void Put(IEngineTarget target, LifetimeClass lifetime, long position, long meant)
    {
        var at = MaskingSites.PlacementAt(lifetime, unchecked((ulong)position));
        var parameters = Relating(lifetime, unchecked((ulong)position));
        var held = _relation.Mask(meant, at, _words, parameters);
        var back = _relation.Unmask(held, at, _words, parameters);
        if (back != meant)
            throw new EmissionException(
                $"The relation contains {meant:X16} at {StoredClasses.Named(lifetime)} {position} as {held:X16} but "
                + $"its inverse reads that back as {back:X16}. A different value than the compiler meant would be "
                + "recovered.");

        _store.WriteLive(
            _description,
            ArrayFor(lifetime),
            target.Constant(WordMasks.Word, held),
            at,
            target,
            _description.Of(Requirement.Store).Parameters);
        Repaint(target, lifetime, position, 1);
    }

    /// <summary>Writes consecutive values from one position in the form each location stores them.</summary>
    public void PutRun(IEngineTarget target, LifetimeClass lifetime, long position, IReadOnlyList<long> meant)
    {
        var held = new long[meant.Count];
        var placed = new ValuePlacement[meant.Count];
        for (var at = 0; at < held.Length; at++)
        {
            var where = MaskingSites.PlacementAt(lifetime, unchecked((ulong)(position + at)));
            var parameters = Relating(lifetime, unchecked((ulong)(position + at)));
            held[at] = _relation.Mask(meant[at], where, _words, parameters);
            var back = _relation.Unmask(held[at], where, _words, parameters);
            if (back != meant[at])
                throw new EmissionException(
                    $"The relation contains {meant[at]:X16} at {StoredClasses.Named(lifetime)} {position + at} as "
                    + $"{held[at]:X16} but its inverse reads that back as {back:X16}. A different value than the "
                    + "compiler meant would be recovered.");

            placed[at] = where;
        }

        _store.WriteLiveRun(_description, ArrayFor(lifetime), held, placed, target, _storeParameters);
        Repaint(target, lifetime, position, meant.Count);
    }

    // The values above are masked while the program is built. Only a run knows the keys of a class that it keys.
    private void Repaint(IEngineTarget target, LifetimeClass lifetime, long position, int count)
    {
        if (count == 0 || !RunKeys(target, lifetime)) return;

        if (_repaint is null)
            throw new EmissionException(
                $"A run keys the {StoredClasses.Named(lifetime)} class and a value of the build would be read with "
                + "the keys of the run.");

        _repaint.Write(target, lifetime, position, count);
    }

    private ApiState ArrayFor(LifetimeClass lifetime)
    {
        return _values.Count == 1 ? _values[0] : CellArrays.ArrayFor(_values, _store, lifetime, _storeParameters);
    }

    private FormParameters Relating(LifetimeClass lifetime, ulong position)
    {
        var storage = StorageOf(lifetime, position);
        if (_storages.TryGetValue(storage, out var parameters)) return parameters;

        parameters = RelationStorages.Parameters(_relation, _parameters, storage, _description);
        _storages[storage] = parameters;

        return parameters;
    }

    private int StorageOf(LifetimeClass lifetime, ulong position)
    {
        if (lifetime is LifetimeClass.Temporary) return _store.StorageOf(lifetime, position, _storeParameters);

        if (_storageOfClass.TryGetValue(lifetime, out var storage)) return storage;

        storage = _store.StorageOf(lifetime, position, _storeParameters);
        _storageOfClass[lifetime] = storage;

        return storage;
    }
}
