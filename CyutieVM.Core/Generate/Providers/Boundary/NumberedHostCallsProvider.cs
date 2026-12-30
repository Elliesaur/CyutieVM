using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>Provides separately named numbered host calls and stores a reference at a chosen place.</summary>
internal sealed partial class NumberedHostCallsProvider : IBoundaryForm
{
    public const string Name = "numbered-host-calls";

    private const string NumberedCalls = "a-run-of-numbered-host-calls";
    private const string SlotAboveAll = "a-place-above-every-location";

    private const string MarkedPlace = "marked-place";

    private const string NumberSpan = "host-call-span";

    private const string NumberOrigin = "host-call-origin";

    private const string NumberStep = "host-call-step";

    private const string FoldsRoutine = "boundaryFolds";
    private const string UnfoldsRoutine = "boundaryUnfolds";

    private const string EncodingPurpose = "spelling";

    private const ulong Domain = 0x42_4F_55_4E_44_4E_55_4DUL;

    private const int LeastBits = Boundaries.TableBits;

    private const int MostBits = 40;

    private const int PlaceSpan = 6;

    private const int LeastSpanBits = 5;

    private const int SpanBitSpan = 4;

    private static readonly MeaningType Word = Boundaries.Word;

    public Requirement Requirement => Requirement.Boundary;

    public string Form => Name;

    public string Crossed => NumberedCalls;

    public string Converted => SlotAboveAll;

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
        var floor = Floored(Boundaries.PastEveryLocation(chosenSoFar));
        var bits = Math.Min(floor + (int)(words.Next() % PlaceSpan), MostBits);
        if (floor > MostBits)
            throw new FormCompositionException(
                $"The Boundary form '{Name}' marks a stored value at bit {floor} or above. The chosen Store form has "
                + $"locations that reach too high for a mark within {MostBits}.");

        var span = Boundaries.Spanning(
            1L << (LeastSpanBits + (int)(words.Next() % SpanBitSpan)), chosenSoFar.Set);

        var parameters = FormParameters.None
            .WithChoice(Boundaries.HostCallsNamed, NumberedCalls)
            .WithChoice(Boundaries.ValuesConverted, SlotAboveAll)
            .WithNumber(MarkedPlace, bits)
            .WithNumber(Boundaries.StoredBits, bits)
            .WithNumber(Boundaries.StoredFold, (long)(words.Next() & (ulong)Boundaries.Masked(bits)))
            .WithNumber(Boundaries.StoredRotation, (long)(words.Next() % (ulong)bits))
            .WithNumber(Boundaries.ReferencesStored, Boundaries.Masked(bits))
            .WithNumber(NumberSpan, span)
            .WithNumber(NumberOrigin, (long)(words.Next() % (ulong)span))
            .WithNumber(NumberStep, (long)((words.Next() % (ulong)span) | 1UL));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    /// <summary>Prices a host call as the call, the placing of its result and the storing of the reference.</summary>
    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int> { [ENodeOp.Syscall] = Cost(parameters) };
    }

    public long CountHostObjects(FormParameters parameters)
    {
        return parameters.Number(Boundaries.ReferencesStored);
    }

    /// <summary>Returns one host call per service named by its assigned number.</summary>
    public IReadOnlyList<ApiMethod> Declaring(FormParameters parameters, RequirementSet set)
    {
        List<ApiMethod> declaring = [];
        foreach (var hostCall in Boundaries.HostCall(set))
            declaring.Add(
                new ApiMethod(
                    Names(hostCall.Named, parameters, set),
                    true,
                    Word,
                    [.. Enumerable.Range(0, hostCall.Words).Select(_ => Word)]));

        return declaring;
    }

    public string Names(string hostCall, FormParameters parameters, RequirementSet set)
    {
        return $"hostCall{Selecting(hostCall, parameters, set)}";
    }

    /// <summary>Returns the number one host call has in this form's own run of host calls.</summary>
    public long Selecting(string hostCall, FormParameters parameters, RequirementSet set)
    {
        var at = Boundaries.PositionOf(hostCall, set);
        var span = parameters.Number(NumberSpan);

        return 1 + (unchecked(at * parameters.Number(NumberStep) + parameters.Number(NumberOrigin)) & (span - 1));
    }

    public long GetHostObjectValue(long reference, FormParameters parameters)
    {
        if (reference == Boundaries.Nothing) return Boundaries.Nothing;

        AssertStored(reference, parameters);
        var bits = parameters.Number(Boundaries.StoredBits);
        var folded = Boundaries.RotateLeft(
            unchecked((ulong)(reference ^ parameters.Number(Boundaries.StoredFold))) & (ulong)Boundaries.Masked(bits),
            parameters.Number(Boundaries.StoredRotation),
            bits);

        return unchecked((long)folded) | (1L << (int)parameters.Number(MarkedPlace));
    }

    public long Stored(long carried, FormParameters parameters)
    {
        if (carried == Boundaries.Nothing) return Boundaries.Nothing;

        var bits = parameters.Number(Boundaries.StoredBits);
        var unturned = Boundaries.RotateRight(
            unchecked((ulong)carried) & (ulong)Boundaries.Masked(bits),
            parameters.Number(Boundaries.StoredRotation),
            bits);

        return unchecked((long)unturned) ^ parameters.Number(Boundaries.StoredFold);
    }

    public bool IsHostObject(long carried, FormParameters parameters)
    {
        return (carried & (1L << (int)parameters.Number(MarkedPlace))) != 0;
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

    private static void AssertStored(long reference, FormParameters parameters)
    {
        if (reference >= 1 && reference <= parameters.Number(Boundaries.ReferencesStored)) return;

        throw new EmissionException(
            $"The Boundary form '{Name}' stores {parameters.Number(Boundaries.ReferencesStored)} host objects "
            + $"separately but {reference} is not one of them.");
    }

    private static int Cost(FormParameters parameters)
    {
        return Boundaries.HostCallCost
               + Boundaries.StoreCost
               + (parameters.Number(Boundaries.StoredRotation) == 0 ? 0 : Boundaries.TurnCost);
    }

    private static int Floored(long past)
    {
        var bits = LeastBits;
        while (bits < Boundaries.Places && Boundaries.Masked(bits) < past) bits++;

        return bits;
    }
}
