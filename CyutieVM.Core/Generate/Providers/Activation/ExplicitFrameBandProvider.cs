using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Control;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>
/// Stores each activation as a record in a band of the activation class above the record that entered it.
/// </summary>
internal sealed partial class ExplicitFrameBandProvider : IActivationForm, IClaimsRun
{
    public const string Name = "explicit-frame-band";

    private const string ClassBand = "a-band-of-the-activation-class";
    private const string EnteredRecordHome = "at-a-home-of-the-entered-record";
    private const string EnteringField = "in-a-field-the-entering-record-reads";

    private const string BandOrigin = "band-origin";

    private const string CursorLocation = "bandCursor";

    private const string DepthLocation = "bandDepth";

    private const string AddressableLocation = "bandLaying";

    private const string RecordGap = "record-gap";

    private const string ReservedLow = "reserved-low";

    private const string ReturnAt = "return-at";
    private const string SavedAt = "saved-at";
    private const string ResultAt = "answer-at";
    private const string ExtentAt = "extent-at";

    private const string PointsFromAt = "points-from-at";

    private const string PointsToAt = "points-to-at";

    private const string AddressableOrigin = "addressable-origin";

    private const string AddressableRunSize = "addressable-run";

    private const string PreservedAt = "preserved-at";

    private const string PreservedFrom = "preserved-from";

    private const string InputBase = "input-base";
    private const string InputStride = "input-stride";

    private const string InputFold = "input-fold";

    private const string OverflowBase = "overflow-base";

    private const string FieldRoutine = "locationOfAField";
    private const string RecordAboveRoutine = "laysARecordAbove";
    private const string AddressableRoutine = "laysPointedAtNothing";
    private const string FitsRoutine = "fitsARecord";
    private const string HomesRoutine = "homeOfAnInput";

    private const int AddressableCost = 1;

    private const long NotionalRecord = 0;

    private const long NoPointer = 0;

    private const int LeastOrigin = 0;

    private const int OriginSpan = 14;

    private const int LeastCeiling = 256;

    private const int LeastTemporaries = 64;

    private const int PreservedWithin = 32;

    private const int Fields = 6;

    private const int PreservedSpan = 2;

    private const int ReservedSpan = 4;

    private const int InputSpan = 4;

    private const int GapSpan = 4;

    private const int LeastPlacedBits = 2;

    private const int PlacedBitSpan = 2;

    private const int EnterCost = 20;

    private const int BeginCost = 1;

    private const int LeaveCost = 9;

    private const int ReturnedCost = 3;

    private const int PreservedCost = 3;

    private const int AddressCost = 3;

    private const int ReadCost = 3;

    private const int WriteCost = 3;

    private const ulong Domain = 0x46_52_41_4D_45_42_41_4EUL;

    private static readonly MeaningType Word = Activations.Word;

    public Requirement Requirement => Requirement.Activation;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [Activations.ActivationRecords, Activations.ActivationValues];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } =
        [ENodeOp.Call, ENodeOp.Return, ENodeOp.FrameAddr];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Store, Activations.AddressableLocations),
        new FormNeed(Requirement.Control, Redirections.ThreadedPosition),
        new FormNeed(Requirement.ExtentAndLifetime, Activations.ExtentGrant)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var held = chosenSoFar.Of(Requirement.Store).Parameters;
        var store = FormCatalog.StoreOf(chosenSoFar, "an Activation form");
        var extent = Activations.ExtentOf(chosenSoFar);
        var free = extent.FreeOf(
            Requirement.Activation,
            LifetimeClass.Dynamic,
            chosenSoFar,
            chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters);

        var ceiling = store.Bound(LifetimeClass.Activation, held);
        var temporaries = store.Bound(LifetimeClass.Temporary, held);
        if (ceiling < LeastCeiling)
            throw new FormCompositionException(
                $"The chosen Store form has {ceiling} locations of the activation class but this form needs at least "
                + $"{LeastCeiling} to place a band of records.");

        if (temporaries < LeastTemporaries)
            throw new FormCompositionException(
                $"The chosen Store form has {temporaries} locations of the temporary class but this form needs at "
                + $"least {LeastTemporaries} to choose what an activation preserves.");

        var words = new WordStream(seed, Domain);
        var bound = chosenSoFar.Set.ActivationBound;

        // A bound of one is the entry activation alone and nothing needs preserving.
        var preserved = bound <= Activations.Alone
            ? 0
            : 1 + (int)(words.Next() % PreservedSpan);

        var reserved = Fields + preserved + (int)(words.Next() % ReservedSpan);
        var preservedAt = (int)(words.Next() % (ulong)(reserved - preserved + 1));
        var fields = Activations.PickFields(reserved, preservedAt, preserved, Fields, words);
        var placed = 1 << (LeastPlacedBits + (int)(words.Next() % PlacedBitSpan));
        var stride = 1 + 2 * (int)(words.Next() % 2);
        var inputs = reserved + (int)(words.Next() % InputSpan);
        var values = Activations.PickValues(
            inputs + ((long)placed * stride),
            chosenSoFar.Set.Needed.Locations(LifetimeClass.Activation),
            words);

        var overflow = values.Base + values.Count;
        var origin = LeastOrigin + (long)(words.Next() % OriginSpan);
        var gap = 1 + (long)(words.Next() % GapSpan);
        var pointed = Activations.PickAddressable(free.Locations, chosenSoFar.Set, words, Name);
        var widest = Widest(overflow, placed, stride, chosenSoFar.Set.Needed.Inputs);
        if (Banded(bound, origin, gap, widest) is { } reaches && reaches >= ceiling)
            throw new FormCompositionException(
                $"The activations of this build nest {bound} records of {widest} locations each above {origin} and "
                + $"reach {reaches}. The chosen Store form has {ceiling} locations of the activation class.");

        var parameters = FormParameters.None
            .WithChoice(Activations.RecordLocation, ClassBand)
            .WithChoice(Activations.PassesInputs, EnteredRecordHome)
            .WithChoice(Activations.PassesResult, EnteringField)
            .WithChoice(Activations.Conventions, Activations.PerProgram)
            .WithNumber(Activations.ActivationBound, bound)
            .WithNumber(Activations.Preserved, preserved)
            .WithNumber(Activations.Ceiling, ceiling)
            .WithNumber(Activations.InputHomes, placed)
            .WithNumber(BandOrigin, origin)
            .WithNumber(RecordGap, gap)
            .WithNumber(ReservedLow, reserved)
            .WithNumber(ReturnAt, fields[0])
            .WithNumber(SavedAt, fields[1])
            .WithNumber(ResultAt, fields[2])
            .WithNumber(ExtentAt, fields[3])
            .WithNumber(PointsFromAt, fields[4])
            .WithNumber(PointsToAt, fields[5])
            .WithNumber(PreservedAt, preservedAt)
            .WithNumber(PreservedFrom, (long)(words.Next() % (PreservedWithin - PreservedSpan)))
            .WithNumber(InputBase, inputs)
            .WithNumber(InputStride, stride)
            .WithNumber(InputFold, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(Activations.ValueBase, values.Base)
            .WithNumber(Activations.ValueCount, values.Count)
            .WithNumber(OverflowBase, overflow)
            .WithNumber(AddressableOrigin, free.From)
            .WithNumber(AddressableRunSize, pointed);

        if (pointed > 0)
            parameters = ClaimedRun.Claiming(parameters, LifetimeClass.Dynamic, free.From, pointed);

        parameters = CallProtocols.AddProtocol(parameters, words, chosenSoFar);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    /// <summary>Returns the size of the run every activation points into. This form claims nothing else.</summary>
    public long ClaimsFor(LifetimeClass lifetime, RequirementSet set)
    {
        return lifetime is LifetimeClass.Dynamic ? Activations.AddressableFor(set) : 0;
    }

    /// <summary>Returns this form's own store locations and their initial values.</summary>
    public IReadOnlyList<InitialWord> Opens(FormParameters parameters)
    {
        return
        [
            new InitialWord(
                LifetimeClass.Activation,
                parameters.Number(BandOrigin) + NotionalRecord + parameters.Number(PointsToAt),
                NoPointer)
        ];
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        var preserved = (int)parameters.Number(Activations.Preserved) * PreservedCost;

        return new Dictionary<ENodeOp, int>
        {
            [ENodeOp.Call] = Entering(parameters) + BeginCost + preserved,
            [ENodeOp.Return] = LeaveCost + ReturnedCost + preserved,
            [ENodeOp.FrameAddr] = Math.Max(AddressCost, Math.Max(ReadCost, WriteCost))
        };
    }

    private static int Entering(FormParameters parameters)
    {
        return EnterCost + (HasAddressableRun(parameters) ? AddressableCost : 0);
    }

    private static bool HasAddressableRun(FormParameters parameters)
    {
        return parameters.Number(AddressableRunSize) > 0;
    }

    public RunningRecord RunningRecordOf(FormParameters parameters)
    {
        return new RunningRecord
        {
            Lifetime = LifetimeClass.Activation,
            From = parameters.Number(BandOrigin),
            To = parameters.Number(Activations.Ceiling),
            RecordIn = CursorLocation,
            Origin = parameters.Number(BandOrigin),
            WidthAt = parameters.Number(ExtentAt),
            Fields = parameters.Number(ReservedLow),
            LinkAt = parameters.Number(SavedAt),
            DepthIn = DepthLocation,
            AddressableFrom = HasAddressableRun(parameters) ? parameters.Number(AddressableOrigin) : null,
            AddressableEndAt = HasAddressableRun(parameters) ? parameters.Number(PointsToAt) : null
        };
    }

    public bool EmitsPreservation(int bound)
    {
        return bound > Activations.Alone;
    }

    /// <summary>Returns the number of locations one activation of a program needs.</summary>
    public int ExtentOf(MeaningProgram program, FormParameters parameters)
    {
        var placed = (int)parameters.Number(Activations.InputHomes);
        var beyond = Math.Max(0, program.Parameters.Count - placed);

        return beyond > 0
            ? (int)parameters.Number(OverflowBase) + beyond * (int)parameters.Number(InputStride)
            : (int)parameters.Number(Activations.ValueBase) + Activations.LocalFor(program);
    }

    public int LiveValues(FormParameters parameters)
    {
        return (int)parameters.Number(Activations.ValueCount);
    }

    public void WriteInvoke(
        IReadOnlyList<ApiMethod> records,
        IReadOnlyList<ApiMethod> locations,
        MeaningOp invocation,
        int extent,
        int pointed,
        MeaningValue returnTo,
        MeaningValue named,
        IEngineTarget target,
        FormParameters parameters)
    {
        Activations.AssertExtent(extent, Name);
        Activations.AssertAddressableRun(pointed, Name);
        if (returnTo.Lifetime is LifetimeClass.Constant)
            Activations.AssertPosition(returnTo.Bits, "where control returns to", Name);

        var passed = Activations.PassedInputs(invocation);
        target.Call(
            records[ActivationRoutines.Enter],
            [target.Constant(Word, extent), returnTo, target.Constant(Word, pointed)]);

        for (var at = 0; at < passed.Count; at++)
            target.Call(
                records[ActivationRoutines.PassInput],
                [
                    named,
                    target.Constant(Word, at),
                    Activations.Stored(
                        target,
                        locations,
                        passed[at],
                        records[ActivationRoutines.PassInput],
                        Activations.Site(target, returnTo, target.Constant(Word, at))),
                    returnTo
                ]);

        target.Call(records[ActivationRoutines.Begin], [named]);
    }

    public MeaningValue WriteTake(
        ApiMethod takes,
        IReadOnlyList<ApiMethod> locations,
        long named,
        int position,
        IEngineTarget target,
        FormParameters parameters)
    {
        Activations.AssertPosition(named, "the program receiving the input", Name);
        Activations.AssertPosition(position, "the input it receives", Name);

        var carried = target.Call(takes, [target.Constant(Word, named), target.Constant(Word, position)])
                      ?? throw new EmissionException(
                          "An input is an integer and the routine that reads it returned none.");

        return Activations.Uncarried(
            target,
            locations,
            carried,
            takes,
            Activations.Site(target, target.Constant(Word, named), target.Constant(Word, position)));
    }

    public void WriteReturn(
        IReadOnlyList<ApiMethod> records,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue? result,
        MeaningValue named,
        IEngineTarget target,
        FormParameters parameters) =>
        Activations.WriteReturn(records, locations, result, named, target);

    public MeaningValue WriteResult(
        ApiMethod takesResult,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue returnTo,
        IEngineTarget target,
        FormParameters parameters) =>
        Activations.WriteResult(takesResult, locations, returnTo, target);

    public MeaningValue WriteLive(
        ApiMethod holds,
        IReadOnlyList<ApiMethod> locations,
        int at,
        long site,
        IEngineTarget target,
        FormParameters parameters) =>
        Activations.WriteLive(holds, locations, at, site, target, LiveValues(parameters), Name);

    public void WriteHolds(
        ApiMethod keeps,
        IReadOnlyList<ApiMethod> locations,
        int at,
        long site,
        MeaningValue word,
        IEngineTarget target,
        FormParameters parameters) =>
        Activations.WriteHolds(keeps, locations, at, site, word, target, LiveValues(parameters), Name);

    public MeaningValue WriteAddressed(
        ApiMethod addresses, int at, IEngineTarget target, FormParameters parameters)
    {
        Activations.AssertAddress(at, Name);

        return target.Call(addresses, [target.Constant(Word, at)])
               ?? throw new EmissionException(
                   "An address is an integer and the routine that returns it returned none.");
    }

    private static long Widest(long overflow, int placed, int stride, int needed)
    {
        return overflow + ((long)Math.Max(0, needed - placed) * stride);
    }

    private static long? Banded(int bound, long origin, long gap, long widest)
    {
        return bound < ProgramFacts.UnboundedActivation
            ? origin + (bound * (widest + gap)) + widest - 1
            : null;
    }
}
