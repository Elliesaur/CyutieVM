namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes what one requirement's reader exposes by capability.</summary>
internal sealed class EngineApi
{
    private readonly Dictionary<string, IReadOnlyList<ApiMethod>> _entries;
    private readonly Dictionary<string, IReadOnlyList<ApiState>> _state;
    private readonly HashSet<string> _written;

    private EngineApi(
        Dictionary<string, IReadOnlyList<ApiMethod>> entries,
        Dictionary<string, IReadOnlyList<ApiState>> state,
        HashSet<string> written)
    {
        _entries = entries;
        _state = state;
        _written = written;
    }

    public static EngineApi Empty { get; } = new(
        new Dictionary<string, IReadOnlyList<ApiMethod>>(StringComparer.Ordinal),
        new Dictionary<string, IReadOnlyList<ApiState>>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal));

    public IReadOnlyDictionary<string, IReadOnlyList<ApiMethod>> Entries => _entries;

    public IReadOnlyDictionary<string, IReadOnlyList<ApiState>> State => _state;

    public IReadOnlyCollection<string> Capabilities => [.. _entries.Keys, .. _state.Keys, .. _written];

    public EngineApi Exposing(string capability, ApiMethod entry)
    {
        return Exposing(capability, [entry]);
    }

    /// <summary>Exposes several routines under one capability in the order the level above reads them.</summary>
    public EngineApi Exposing(string capability, IReadOnlyList<ApiMethod> family)
    {
        RefuseDuplicate(capability);

        if (family.Count == 0)
            throw new ArgumentException(
                $"'{capability}' exposes no routine and nothing above reaches it.", nameof(family));

        foreach (var entry in family)
            if (entry is null)
                throw new ArgumentException($"A routine of '{capability}' is null.", nameof(family));

        var entries = new Dictionary<string, IReadOnlyList<ApiMethod>>(_entries, StringComparer.Ordinal)
        {
            [capability] = [.. family]
        };

        return new EngineApi(
            entries,
            new Dictionary<string, IReadOnlyList<ApiState>>(_state, StringComparer.Ordinal),
            new HashSet<string>(_written, StringComparer.Ordinal));
    }

    public EngineApi Holding(string capability, ApiState state)
    {
        return Holding(capability, [state]);
    }

    /// <summary>Stores several states under one capability in the order the level above reads them.</summary>
    public EngineApi Holding(string capability, IReadOnlyList<ApiState> states)
    {
        RefuseDuplicate(capability);

        if (states.Count == 0)
            throw new ArgumentException($"'{capability}' has no state and nothing above can use it.", nameof(states));

        var held = new Dictionary<string, IReadOnlyList<ApiState>>(_state, StringComparer.Ordinal)
        {
            [capability] = [.. states]
        };

        return new EngineApi(
            new Dictionary<string, IReadOnlyList<ApiMethod>>(_entries, StringComparer.Ordinal),
            held,
            new HashSet<string>(_written, StringComparer.Ordinal));
    }

    /// <summary>Publishes a capability that the form writes into the body of its caller.</summary>
    public EngineApi Writing(string capability)
    {
        RefuseDuplicate(capability);

        var written = new HashSet<string>(_written, StringComparer.Ordinal) { capability };

        return new EngineApi(
            new Dictionary<string, IReadOnlyList<ApiMethod>>(_entries, StringComparer.Ordinal),
            new Dictionary<string, IReadOnlyList<ApiState>>(_state, StringComparer.Ordinal),
            written);
    }

    public bool Writes(string capability)
    {
        return _written.Contains(capability);
    }

    public ApiMethod EntryFor(string capability)
    {
        var family = EntriesFor(capability);

        return family.Count == 1
            ? family[0]
            : throw new EmissionException(
                $"'{capability}' exposes {family.Count} routines and no one of them is the routine it names.");
    }

    public IReadOnlyList<ApiMethod> EntriesFor(string capability)
    {
        return _entries.TryGetValue(capability, out var family)
            ? family
            : throw new EmissionException(Elsewhere(capability, "exposed as a routine"));
    }

    public ApiState StateFor(string capability)
    {
        var states = GetStates(capability);

        return states.Count == 1
            ? states[0]
            : throw new EmissionException(
                $"'{capability}' contains {states.Count} states and no single state can be returned for it.");
    }

    public bool HasStates(string capability)
    {
        return _state.ContainsKey(capability);
    }

    public IReadOnlyList<ApiState> GetStates(string capability)
    {
        return _state.TryGetValue(capability, out var states)
            ? states
            : throw new EmissionException(Elsewhere(capability, "held"));
    }

    private string Elsewhere(string capability, string requested)
    {
        if (_written.Contains(capability))
            return $"'{capability}' is written into each user and is not {requested}.";

        if (_state.ContainsKey(capability))
            return $"'{capability}' is stored by this interface and is not {requested}.";

        return _entries.ContainsKey(capability)
            ? $"'{capability}' is exposed by this interface as a routine and is not {requested}."
            : $"This interface publishes nothing for '{capability}'.";
    }

    private void RefuseDuplicate(string capability)
    {
        if (capability.Length == 0)
            throw new ArgumentException("A API declares the capability it publishes.", nameof(capability));

        if (_entries.ContainsKey(capability) || _state.ContainsKey(capability)
            || _written.Contains(capability))
            throw new EmissionException($"This API already publishes '{capability}'.");
    }
}
