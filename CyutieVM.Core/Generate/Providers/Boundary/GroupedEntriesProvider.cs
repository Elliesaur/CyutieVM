using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>
/// Shares each of a few host calls among a group of services told apart by a selector. A reference is stored above the
/// store.
/// </summary>
internal sealed partial class GroupedEntriesProvider : IBoundaryForm
{
    public const string Name = "grouped-entries";

    private const string EncodingPurpose = "spelling";

    private const string FewEntriesWithSelector = "a-few-entries-each-taking-a-selector";
    private const string RunAboveAll = "a-run-above-every-location";

    private const string StoredOrigin = "carried-origin";

    private const string EntryNumber = "entry-number";

    private const string Grouped = "groups-chosen";

    private const string GroupOrigin = "group-origin";

    private const string SelectorSpan = "selector-span";

    private const string SelectorOrigin = "selector-origin";

    private const string SelectorStep = "selector-step";

    private const string AboveRoutine = "boundaryAbove";
    private const string BelowRoutine = "boundaryBelow";
    private const string WithinRoutine = "boundaryWithin";

    private const ulong Domain = 0x42_4F_55_4E_44_47_52_50UL;

    private const int LeastBits = Boundaries.TableBits;

    private const int MostBits = 40;

    private const int BitSpan = 6;

    private const int LeastPast = 1;

    private const int PastSpan = 4096;

    private const int LeastSpanBits = 5;

    private const int SpanBitSpan = 4;

    private const int LeastGroups = 2;

    private const int GroupSpan = 3;

    private static readonly MeaningType Word = Boundaries.Word;

    public Requirement Requirement => Requirement.Boundary;

    public string Form => Name;

    public string Crossed => FewEntriesWithSelector;

    public string Converted => RunAboveAll;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [Boundaries.ConvertsValues, Boundaries.HostServices];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [ENodeOp.Syscall];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Store, Boundaries.AddressableLocations),
        new FormNeed(Requirement.Activation, Boundaries.ActivationRecords)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var bits = LeastBits + (int)(words.Next() % BitSpan);
        var past = Boundaries.GetPositionPastTags(chosenSoFar);
        var origin = past + LeastPast + (long)(words.Next() % PastSpan);
        if (bits > MostBits || origin + Boundaries.Masked(bits) < origin)
            throw new FormCompositionException(
                $"The Boundary form '{Name}' counts stored references from {origin} but a run of {bits} bits above "
                + $"that does not fit a whole value. Locations and tagged values lie below {past}.");

        var span = Boundaries.Spanning(
            1L << (LeastSpanBits + (int)(words.Next() % SpanBitSpan)), chosenSoFar.Set);

        var parameters = FormParameters.None
            .WithChoice(Boundaries.HostCallsNamed, FewEntriesWithSelector)
            .WithChoice(Boundaries.ValuesConverted, RunAboveAll)
            .WithNumber(StoredOrigin, origin)
            .WithNumber(Boundaries.StoredBits, bits)
            .WithNumber(Boundaries.StoredFold, (long)(words.Next() & (ulong)Boundaries.Masked(bits)))
            .WithNumber(Boundaries.StoredRotation, (long)(words.Next() % (ulong)bits))
            .WithNumber(Boundaries.ReferencesStored, Boundaries.Masked(bits))
            .WithNumber(EntryNumber, 1 + (long)(words.Next() % (ulong)span))
            .WithNumber(Grouped, LeastGroups + (long)(words.Next() % GroupSpan))
            .WithNumber(GroupOrigin, (long)(words.Next() % (LeastGroups + GroupSpan)))
            .WithNumber(SelectorSpan, span)
            .WithNumber(SelectorOrigin, (long)(words.Next() % (ulong)span))
            .WithNumber(SelectorStep, (long)((words.Next() % (ulong)span) | 1UL));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    /// <summary>Prices a host call as the group's entry taken twice plus the storing of the reference.</summary>
    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int> { [ENodeOp.Syscall] = Cost(parameters) };
    }

    public long CountHostObjects(FormParameters parameters)
    {
        return parameters.Number(Boundaries.ReferencesStored);
    }

    /// <summary>Returns one host call per group in group numbering order.</summary>
    public IReadOnlyList<ApiMethod> Declaring(FormParameters parameters, RequirementSet set)
    {
        List<ApiMethod> declared = [];
        for (var group = 0; group < Groups(parameters, set); group++)
            declared.Add(new ApiMethod(Entry(group, parameters), true, Word, [Word, Word, Word]));

        return declared;
    }

    public string Names(string hostCall, FormParameters parameters, RequirementSet set)
    {
        return Entry(GroupOf(hostCall, parameters, set), parameters);
    }

    private static int GroupOf(string hostCall, FormParameters parameters, RequirementSet set)
    {
        var at = Boundaries.PositionOf(hostCall, set);

        return (int)((at + parameters.Number(GroupOrigin)) % Groups(parameters, set));
    }

    /// <summary>Returns the selector the callee uses to distinguish one host call from another.</summary>
    public long Selecting(string hostCall, FormParameters parameters, RequirementSet set)
    {
        var at = Boundaries.PositionOf(hostCall, set);
        var span = parameters.Number(SelectorSpan);

        return 1 + (unchecked(at * parameters.Number(SelectorStep) + parameters.Number(SelectorOrigin))
                    & (span - 1));
    }

    public long GetHostObjectValue(long reference, FormParameters parameters)
    {
        if (reference == Boundaries.Nothing) return Boundaries.Nothing;

        AssertStored(reference, parameters);
        var bits = parameters.Number(Boundaries.StoredBits);
        var folded = Boundaries.RotateLeft(
            unchecked((ulong)(reference ^ parameters.Number(Boundaries.StoredFold)))
            & (ulong)Boundaries.Masked(bits),
            parameters.Number(Boundaries.StoredRotation),
            bits);

        return unchecked((long)folded) + parameters.Number(StoredOrigin);
    }

    public long Stored(long carried, FormParameters parameters)
    {
        if (carried == Boundaries.Nothing) return Boundaries.Nothing;

        var bits = parameters.Number(Boundaries.StoredBits);
        var unturned = Boundaries.RotateRight(
            unchecked((ulong)(carried - parameters.Number(StoredOrigin))) & (ulong)Boundaries.Masked(bits),
            parameters.Number(Boundaries.StoredRotation),
            bits);

        return unchecked((long)unturned) ^ parameters.Number(Boundaries.StoredFold);
    }

    public bool IsHostObject(long carried, FormParameters parameters)
    {
        return carried >= parameters.Number(StoredOrigin);
    }

    public MeaningValue? WriteCross(
        IReadOnlyList<ApiMethod> converters,
        IReadOnlyList<ApiMethod> services,
        MeaningOp hostCall,
        CrossedWords held,
        IEngineTarget target,
        FormParameters parameters,
        RequirementSet set)
    {
        return Boundaries.WriteHostCall(converters, services, hostCall, held, target, Name, set);
    }

    public void WriteEntry(
        ActivationAccess access,
        MeaningProgram entry,
        long named,
        int extent,
        IReadOnlyList<MeaningValue> received,
        IEngineTarget target,
        FormParameters parameters)
    {
        Boundaries.WriteHostEntry(access, entry, named, extent, received, target, Name);
    }

    private static int Groups(FormParameters parameters, RequirementSet set)
    {
        return (int)Math.Min(parameters.Number(Grouped), Boundaries.HostCall(set).Count);
    }

    private static string Entry(int group, FormParameters parameters)
    {
        return $"entry{parameters.Number(EntryNumber) + group}";
    }

    private static void AssertStored(long reference, FormParameters parameters)
    {
        if (reference >= 1 && reference <= parameters.Number(Boundaries.ReferencesStored)) return;

        throw new EmissionException(
            $"The Boundary form '{Name}' stores {parameters.Number(Boundaries.ReferencesStored)} host objects "
            + $"separately but {reference} is not one of them.");
    }

    private static int Cost(FormParameters parameters)
    {
        return Boundaries.HostCallCost * (1 + Boundaries.Widest)
               + Boundaries.StoreCost
               + (parameters.Number(Boundaries.StoredRotation) == 0 ? 0 : Boundaries.TurnCost);
    }
}
