using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>
///     Has one host call for every service. A value tells them apart. A form above it decides how a request looks.
/// </summary>
internal abstract partial class OneEntryProvider : IBoundaryForm
{
    private const string EncodingPurpose = "spelling";

    private const string SelectorEntry = "one-entry-taking-a-selector";
    private const string RunAboveAll = "a-run-above-every-location";

    private const string StoredOrigin = "carried-origin";

    private const string EntryNumber = "entry-number";

    private const string SelectorSpan = "selector-span";

    private const string SelectorOrigin = "selector-origin";

    private const string SelectorStep = "selector-step";

    private const string AboveRoutine = "boundaryAbove";
    private const string BelowRoutine = "boundaryBelow";
    private const string WithinRoutine = "boundaryWithin";

    private const int LeastBits = Boundaries.TableBits;

    private const int MostBits = 40;

    private const int BitSpan = 6;

    private const int LeastPast = 1;

    private const int PastSpan = 4096;

    private const int LeastSpanBits = 5;

    private const int SpanBitSpan = 4;

    private static readonly MeaningType Word = Boundaries.Word;

    public Requirement Requirement => Requirement.Boundary;

    public abstract string Form { get; }

    public string Crossed => SelectorEntry;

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

    public virtual bool BorrowsHands => false;

    protected abstract ulong Domain { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var bits = LeastBits + (int)(words.Next() % BitSpan);
        var past = Boundaries.GetPositionPastTags(chosenSoFar);
        var origin = past + LeastPast + (long)(words.Next() % PastSpan);
        if (bits > MostBits || origin + Boundaries.Masked(bits) < origin)
            throw new FormCompositionException(
                $"The Boundary form '{Form}' counts stored references from {origin} but a run of {bits} bits above "
                + $"that does not fit a whole value. Locations and tagged values lie below {past}.");

        var span = Boundaries.Spanning(
            1L << (LeastSpanBits + (int)(words.Next() % SpanBitSpan)), chosenSoFar.Set);

        var parameters = FormParameters.None
            .WithChoice(Boundaries.HostCallsNamed, SelectorEntry)
            .WithChoice(Boundaries.ValuesConverted, RunAboveAll)
            .WithNumber(StoredOrigin, origin)
            .WithNumber(Boundaries.StoredBits, bits)
            .WithNumber(Boundaries.StoredFold, (long)(words.Next() & (ulong)Boundaries.Masked(bits)))
            .WithNumber(Boundaries.StoredRotation, (long)(words.Next() % (ulong)bits))
            .WithNumber(Boundaries.ReferencesStored, Boundaries.Masked(bits))
            .WithNumber(EntryNumber, 1 + (long)(words.Next() % (ulong)span))
            .WithNumber(SelectorSpan, span)
            .WithNumber(SelectorOrigin, (long)(words.Next() % (ulong)span))
            .WithNumber(SelectorStep, (long)((words.Next() % (ulong)span) | 1UL));

        parameters = Extended(parameters, words);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public virtual WordMixer? SealsOf(FormParameters parameters)
    {
        return null;
    }

    /// <summary>Prices a host call as the one entry taken twice plus the storing of the reference.</summary>
    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int> { [ENodeOp.Syscall] = Cost(parameters) };
    }

    public long CountHostObjects(FormParameters parameters)
    {
        return parameters.Number(Boundaries.ReferencesStored);
    }

    public IReadOnlyList<ApiMethod> Declaring(FormParameters parameters, RequirementSet set)
    {
        return
        [
            new ApiMethod(Names(Boundaries.Services[0], parameters, set), true, Word, [Word, Word, Word])
        ];
    }

    public string Names(string hostCall, FormParameters parameters, RequirementSet set)
    {
        Boundaries.PositionOf(hostCall, set);

        return $"entry{parameters.Number(EntryNumber)}";
    }

    /// <summary>Returns the selector the callee uses to tell one host call from another.</summary>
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
        return Boundaries.WriteHostCall(converters, services, hostCall, held, target, Form, set);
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
        Boundaries.WriteHostEntry(access, entry, named, extent, received, target, Form);
    }

    /// <summary>Adds what this form chooses on top.</summary>
    protected virtual FormParameters Extended(FormParameters parameters, WordStream words)
    {
        return parameters;
    }

    private void AssertStored(long reference, FormParameters parameters)
    {
        if (reference >= 1 && reference <= parameters.Number(Boundaries.ReferencesStored)) return;

        throw new EmissionException(
            $"The Boundary form '{Form}' stores {parameters.Number(Boundaries.ReferencesStored)} host objects "
            + $"separately but {reference} is not one of them.");
    }

    private static int Cost(FormParameters parameters)
    {
        return Boundaries.HostCallCost * (1 + Boundaries.Widest)
               + Boundaries.StoreCost
               + (parameters.Number(Boundaries.StoredRotation) == 0 ? 0 : Boundaries.TurnCost);
    }
}
