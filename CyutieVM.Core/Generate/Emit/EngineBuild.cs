using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Represents one emission.</summary>
internal sealed class EngineBuild
{
    private readonly Dictionary<Requirement, EngineApi> _variants = new();
    private readonly Dictionary<Requirement, Dictionary<int, EngineApi>> _slots = new();

    private Requirement? _emitting;
    private int? _slot;
    private bool _threading;

    public EngineBuild(IEngineTarget target, FormDescription description, SlotRun run, VariantAssignment variant)
    {
        Target = target;
        Description = description;
        Run = run;
        Variant = variant;

        if (variant.Run.First != run.First || variant.Run.Count != run.Count)
            throw new EmissionException(
                $"This build emits over {run} and its assignment divides a program between {variant.Run}. A stretch "
                + "would be read by a slot nothing built.");
    }

    public IEngineTarget Target { get; }

    public FormDescription Description { get; }

    public SlotRun Run { get; }

    /// <summary>Gets which slot reads which part of the program this engine runs.</summary>
    public VariantAssignment Variant { get; }

    /// <summary>Gets the slot being emitted. Throws if read outside a per-slot emission.</summary>
    public int Slot =>
        _slot ?? throw new EmissionException(
            "No per slot requirement is emitting and there is no slot this is being written for.");

    /// <summary>
    /// Opens the single emission of a shared requirement. Throws if the description chose no form for it.
    /// </summary>
    public void Emitting(Requirement requirement)
    {
        Opening(requirement);

        if (EmitsPerSlot(requirement))
            throw new EmissionException(
                $"The {requirement} form '{Description.Of(requirement).Form}' reads a program and is emitted once a "
                + $"slot. Emitting it once would build {Run.Count} readers of one body.");

        if (_variants.ContainsKey(requirement))
            throw new EmissionException($"{requirement} has already emitted its reader.");

        _emitting = requirement;
        _slot = null;
        Target.Qualifying(null);
    }

    public void Emitting(Requirement requirement, int slot)
    {
        Opening(requirement);

        if (!EmitsPerSlot(requirement))
            throw new EmissionException(
                $"The {requirement} form '{Description.Of(requirement).Form}' decides what is stored and is emitted "
                + "once. A slot of it is a reader the variant does not contain.");

        var absolute = Run.Absolute(slot);
        if (Reading(requirement).ContainsKey(slot))
            throw new EmissionException($"{requirement} has already emitted the reader of slot {absolute}.");

        _emitting = requirement;
        _slot = slot;
        Target.Qualifying(absolute);
    }

    /// <summary>Declares once the part of a per-slot reader that the whole variant shares.</summary>
    public EngineApi Threading(Func<EngineApi> declaring)
    {
        var requirement = _emitting
                          ?? throw new EmissionException(
                              "Nothing is emitting and there is no reader for the variant to thread through.");

        if (_slot is null)
            throw new EmissionException(
                $"{requirement} is emitted once and the variant threads all of its reader. None of it belongs to a "
                + "slot.");

        if (_variants.TryGetValue(requirement, out var threaded)) return threaded;

        if (_threading)
            throw new EmissionException(
                $"The {requirement} reader is already declaring what the variant threads.");

        _threading = true;
        Target.Qualifying(null);
        var seam = declaring() ?? throw new EmissionException(
            $"The {requirement} reader declares no API for what the variant threads.");

        Target.Qualifying(Run.Absolute(Slot));
        _threading = false;

        foreach (var capability in seam.Capabilities)
            if (!WriterCapabilities.IsWholeVariant(requirement, capability))
                throw new EmissionException(
                    $"The {requirement} reader threads '{capability}' through every slot but that capability is a "
                    + "slot's own decoding. No two slots need to agree about it.");

        _variants[requirement] = seam;

        return seam;
    }

    /// <summary>Publishes what the emitting requirement's reader exposes and closes its emission.</summary>
    public void Publish(Requirement requirement, EngineApi seam)
    {
        if (_emitting is not { } open)
            throw new EmissionException(
                $"Nothing is emitting and {requirement} has no reader to publish an API for.");

        if (open != requirement)
            throw new EmissionException($"{open} is emitting and the API published is {requirement}'s.");

        if (_threading)
            throw new EmissionException(
                $"The {requirement} reader is declaring what the variant threads and its own API is not published "
                + "yet.");

        if (_slot is { } slot)
        {
            AssertNoState(requirement, seam);
            AssertSplit(requirement, seam);
            AssertPublishes(requirement, Both(requirement, seam));
            Reading(requirement)[slot] = seam;
        }
        else
        {
            AssertPublishes(requirement, seam);
            _variants[requirement] = seam;
        }

        _emitting = null;
        _slot = null;
        Target.Qualifying(null);
    }

    /// <summary>Returns the API published by a requirement below the emitting one.</summary>
    public EngineApi ApiOf(Requirement requirement)
    {
        if (_emitting is not { } open)
            throw new EmissionException(
                $"Nothing is emitting and there is nothing {requirement}'s API would be read by.");

        if (!FormDependencies.Permits(open, requirement))
            throw new EmissionException(
                $"{open} may not build on {requirement} and its reader does not reach that API.");

        if (!EmitsPerSlot(requirement))
            return _variants.TryGetValue(requirement, out var shared)
                ? shared
                : throw new EmissionException(
                    $"{requirement} has published no API. {open} cannot use it.");

        if (_slot is { } slot)
            return Reading(requirement).TryGetValue(slot, out var read)
                ? Both(requirement, read)
                : throw new EmissionException(
                    $"{requirement} has published no API for slot {Run.Absolute(slot)} and {open} reaches none of the "
                    + "readers beside it.");

        return _variants.TryGetValue(requirement, out var threaded)
            ? threaded
            : throw new EmissionException(
                $"{open} is emitted once and {requirement} is emitted once a slot. None of its {Run.Count} APIs is the "
                + $"one {open} builds on. A shared reader reaches only what the whole variant threads and this one "
                + "threads nothing.");
    }

    /// <summary>Returns the API one requirement published to a caller outside any emission.</summary>
    public EngineApi Api(Requirement requirement, int? slot = null)
    {
        if (!EmitsPerSlot(requirement))
            return slot is null
                ? _variants.TryGetValue(requirement, out var shared)
                    ? shared
                    : throw new EmissionException($"{requirement} has published no API.")
                : throw new EmissionException(
                    $"{requirement} is emitted once and a slot of its API is a reader the variant does not contain.");

        if (slot is not { } reading)
            throw new EmissionException(
                $"{requirement} is emitted once a slot and no one of its {Run.Count} APIs is the API it published.");

        return Reading(requirement).TryGetValue(reading, out var read)
            ? Both(requirement, read)
            : throw new EmissionException(
                $"{requirement} has published no API for slot {Run.Absolute(reading)}.");
    }

    /// <summary>Returns whether one requirement has published its API for every slot that reads anything.</summary>
    public bool Published(Requirement requirement)
    {
        if (!EmitsPerSlot(requirement)) return _variants.ContainsKey(requirement);

        return _slots.TryGetValue(requirement, out var read) && read.Count == Run.Count;
    }

    /// <summary>Returns a value chosen for this purpose, this requirement and the slot being emitted.</summary>
    public ulong WordFor(string purpose)
    {
        var requirement = _emitting
                          ?? throw new EmissionException(
                              "Nothing is emitting and there is no requirement a chosen value belongs to.");

        if (_slot is not { } slot)
            throw new EmissionException(
                $"{requirement} is emitted once and a value of one slot's would be read by every slot there is.");

        return Variant.WordFor(requirement, Run.Absolute(slot), purpose);
    }

    private bool EmitsPerSlot(Requirement requirement)
    {
        return Description.Forms.TryGetValue(requirement, out var chosen) && chosen.EmitsPerSlot;
    }

    private Dictionary<int, EngineApi> Reading(Requirement requirement)
    {
        if (_slots.TryGetValue(requirement, out var read)) return read;

        return _slots[requirement] = new Dictionary<int, EngineApi>();
    }

    private EngineApi Both(Requirement requirement, EngineApi read)
    {
        if (!_variants.TryGetValue(requirement, out var threaded)) return read;

        var seam = read;
        foreach (var (capability, family) in threaded.Entries) seam = seam.Exposing(capability, family);

        foreach (var (capability, states) in threaded.State) seam = seam.Holding(capability, states);

        return seam;
    }

    private void Opening(Requirement requirement)
    {
        if (_emitting is { } open)
            throw new EmissionException(
                $"{open} is emitting and has published no API. {requirement} cannot begin.");

        if (!Description.Forms.ContainsKey(requirement))
            throw new EmissionException(
                $"This description chooses no form for {requirement} and there is no reader to emit.");

        AssertEverySlotIsRead(requirement);
    }

    private void AssertEverySlotIsRead(Requirement beginning)
    {
        foreach (var (requirement, read) in _slots)
        {
            if (requirement == beginning || read.Count == Run.Count) continue;

            throw new EmissionException(
                $"{requirement} is emitted once a slot and has published {read.Count} of {Run.Count}. {beginning} "
                + "would read the API of a reader that was never built.");
        }
    }

    private void AssertNoState(Requirement requirement, EngineApi seam)
    {
        if (seam.State.Count == 0) return;

        throw new EmissionException(
            $"The {requirement} form '{Description.Of(requirement).Form}' is emitted once a slot and contains "
            + $"{seam.State.Count} states on its API. A state that two slots both reach is one declaration for "
            + "the whole variant.");
    }

    private void AssertSplit(Requirement requirement, EngineApi seam)
    {
        foreach (var capability in seam.Capabilities)
        {
            if (!WriterCapabilities.IsWholeVariant(requirement, capability)) continue;

            throw new EmissionException(
                $"The {requirement} reader of slot {Run.Absolute(Slot)} publishes '{capability}' that the whole "
                + "variant threads and every slot would declare one of its own.");
        }
    }

    private void AssertPublishes(Requirement requirement, EngineApi seam)
    {
        var published = Description.Of(requirement).Parameters.Capabilities;

        foreach (var capability in published)
            if (!seam.Entries.ContainsKey(capability) && !seam.State.ContainsKey(capability)
                && !seam.Writes(capability)
                && !(!Target.RunByClr && WriterCapabilities.IsRelatingBuild(requirement, capability))
                && !(Target.Keys is not null && WriterCapabilities.IsUnkeyedBuild(requirement, capability)))
                throw new EmissionException(
                    $"The {requirement} form '{Description.Of(requirement).Form}' publishes '{capability}' but its API "
                    + "does not. A form above it reaches nothing for a need the catalog admitted.");

        foreach (var capability in seam.Capabilities)
            if (!published.Contains(capability))
                throw new EmissionException(
                    $"The {requirement} API publishes '{capability}' but the form '{Description.Of(requirement).Form}' "
                    + "does not. Nothing could have needed it.");
    }
}
