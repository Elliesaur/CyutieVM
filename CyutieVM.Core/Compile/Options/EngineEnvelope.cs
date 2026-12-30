using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Compile.Options;

/// <summary>Represents the bounds a licensee sets on the engines a build may choose.</summary>
internal sealed record EngineEnvelope
{
    private readonly FormDescription? _description;

    /// <summary>The envelope of a build with no licensee. It withholds nothing.</summary>
    public static EngineEnvelope Anything { get; } = new();

    /// <summary>Gets the names of the operations a set may not contain.</summary>
    public IReadOnlyList<string> Withheld { get; init; } = [];

    /// <summary>Gets the most positions a set may contain or <c>null</c> for as many as its table names.</summary>
    public int? Widest { get; init; }

    /// <summary>Gets the names of the forms that may be chosen for a requirement.</summary>
    public IReadOnlyDictionary<Requirement, IReadOnlyList<string>> AllowedForms { get; init; } =
        new Dictionary<Requirement, IReadOnlyList<string>>();

    /// <summary>Gets the forms a licensee fixes. The keys are the engine and then the requirement.</summary>
    public IReadOnlyDictionary<int, IReadOnlyDictionary<Requirement, string>> FixedAt { get; init; } =
        new Dictionary<int, IReadOnlyDictionary<Requirement, string>>();

    /// <summary>Gets the names of the state homes an engine may not use.</summary>
    public IReadOnlyList<string> BarredHomes { get; init; } = [];

    /// <summary>Gets the names of the call protocols an engine may not use.</summary>
    public IReadOnlyList<string> BarredProtocols { get; init; } = [];

    /// <summary>Gets the numbers of the storages an engine's relation may not use.</summary>
    public IReadOnlyList<int> BarredStorages { get; init; } = [];

    /// <summary>Gets whether the engine chooses a second Program form for the programs it runs fast.</summary>
    public bool MixesProgramForms { get; init; }

    /// <summary>Gets whether a chosen Program form that flattens control flow is replaced by a faster one.</summary>
    public bool AvoidsFlattening { get; init; }

    /// <summary>Gets the engine of a stack this envelope chooses for. Engine 0 runs the program.</summary>
    public int Engine { get; init; }

    /// <summary>Gets the description a licensee pins or <c>null</c> where this build chooses its own.</summary>
    public FormDescription? Supplied
    {
        get => _description;
        init => _description = value is { HasSuppliedDescription: true }
            ? throw new ArgumentException(
                "This description declares an envelope that pins another description. That cannot be written down "
                + "because the pins would never end.", nameof(value))
            : value;
    }

    /// <summary>Determines equality with the lists and tables compared by value.</summary>
    public bool Equals(EngineEnvelope? other)
    {
        return other is not null
               && Widest == other.Widest
               && Engine == other.Engine
               && MixesProgramForms == other.MixesProgramForms
               && AvoidsFlattening == other.AvoidsFlattening
               && SameNames(Withheld, other.Withheld)
               && SameNames(BarredHomes, other.BarredHomes)
               && SameNames(BarredProtocols, other.BarredProtocols)
               && BarredStorages.Order().SequenceEqual(other.BarredStorages.Order())
               && SamePermitted(other.AllowedForms)
               && SameFixes(other.FixedAt)
               && Equals(_description, other._description);
    }

    public override int GetHashCode()
    {
        var names = 0;
        foreach (var one in Withheld) names ^= StringComparer.Ordinal.GetHashCode(one);

        var permitted = 0;
        foreach (var (requirement, forms) in AllowedForms)
        foreach (var form in forms)
            permitted ^= HashCode.Combine(requirement, StringComparer.Ordinal.GetHashCode(form));

        var fixes = 0;
        foreach (var (engine, forms) in FixedAt)
        foreach (var (requirement, form) in forms)
            fixes ^= HashCode.Combine(engine, requirement, StringComparer.Ordinal.GetHashCode(form));

        var homes = 0;
        foreach (var one in BarredHomes) homes ^= StringComparer.Ordinal.GetHashCode(one);

        var protocols = 0;
        foreach (var one in BarredProtocols) protocols ^= StringComparer.Ordinal.GetHashCode(one);

        var storages = 0;
        foreach (var one in BarredStorages) storages ^= one;

        return HashCode.Combine(
            Widest, Engine, names, permitted, fixes, _description,
            HashCode.Combine(homes, protocols, storages, MixesProgramForms, AvoidsFlattening));
    }

    /// <summary>
    ///     Returns the envelope for the compile of one engine of a stack. That engine's pins become those of engine 0.
    /// </summary>
    public EngineEnvelope ForEngine(int engine)
    {
        if (engine < 0)
            throw new ArgumentOutOfRangeException(nameof(engine), engine, "Engine 0 is the one that runs the program.");

        Dictionary<int, IReadOnlyDictionary<Requirement, string>> own = [];
        if (FixedAt.TryGetValue(engine, out var fixes)) own[0] = fixes;

        return this with { Engine = 0, FixedAt = own };
    }

    /// <summary>
    ///     Returns the form this envelope fixes for a requirement at its engine or <c>null</c> where it fixes none.
    /// </summary>
    public string? FixedForm(Requirement requirement)
    {
        return FixedAt.TryGetValue(Engine, out var fixes) && fixes.TryGetValue(requirement, out var form)
            ? form
            : null;
    }

    /// <summary>Returns why no engine can be chosen inside this envelope or <c>null</c> when one can.</summary>
    public string? GetUnsatisfiableReason(IReadOnlyList<string> required, int floor)
    {
        foreach (var one in required)
            if (Withheld.Contains(one, StringComparer.Ordinal))
                return $"it withholds '{one}' but this build requires it in every set it draws";

        if (Widest is not { } widest) return null;

        if (widest < floor)
            return $"it permits at most {widest} operations and a set reaching every function of two bits "
                   + $"and every sense of a jump needs {floor}";

        return widest < required.Count
            ? $"it permits at most {widest} operations and this build requires {required.Count} of them"
            : null;
    }

    /// <summary>Returns why a form is not permitted for a requirement or <c>null</c> where it is.</summary>
    public string? GetNotPermittedReason(Requirement requirement, string form)
    {
        if (FixedForm(requirement) is { } fixedForm)
            return string.Equals(form, fixedForm, StringComparison.Ordinal)
                ? null
                : $"it fixes {requirement} as '{fixedForm}' at engine {Engine}";

        return GetUnlistedReason(requirement, form);
    }

    public bool Lists(Requirement requirement, string form)
    {
        return AllowedForms.TryGetValue(requirement, out var permitted)
               && permitted.Contains(form, StringComparer.Ordinal);
    }

    /// <summary>
    ///     Returns why a form is not permitted as the second Program form or <see langword="null" />. A fixed form only
    ///     binds the first one.
    /// </summary>
    public string? GetNotPermittedSecondReason(string form)
    {
        return GetUnlistedReason(Requirement.Program, form);
    }

    private string? GetUnlistedReason(Requirement requirement, string form)
    {
        if (!AllowedForms.TryGetValue(requirement, out var permitted) || permitted.Count == 0) return null;

        return permitted.Contains(form, StringComparer.Ordinal)
            ? null
            : $"it permits only {string.Join(", ", permitted.Select(one => $"'{one}'"))} for {requirement}";
    }

    private static bool SameNames(IReadOnlyList<string> one, IReadOnlyList<string> other)
    {
        return one.Order(StringComparer.Ordinal).SequenceEqual(other.Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private bool SamePermitted(IReadOnlyDictionary<Requirement, IReadOnlyList<string>> other)
    {
        foreach (var requirement in Enum.GetValues<Requirement>())
        {
            var mine = AllowedForms.TryGetValue(requirement, out var ours) ? ours : [];
            var theirs = other.TryGetValue(requirement, out var their) ? their : [];
            if (!SameNames(mine, theirs)) return false;
        }

        return true;
    }

    private bool SameFixes(IReadOnlyDictionary<int, IReadOnlyDictionary<Requirement, string>> other)
    {
        if (FixedAt.Count != other.Count) return false;

        foreach (var (engine, fixes) in FixedAt)
        {
            if (!other.TryGetValue(engine, out var theirs) || fixes.Count != theirs.Count) return false;

            foreach (var (requirement, form) in fixes)
                if (!theirs.TryGetValue(requirement, out var their)
                    || !string.Equals(form, their, StringComparison.Ordinal))
                    return false;
        }

        return true;
    }
}
