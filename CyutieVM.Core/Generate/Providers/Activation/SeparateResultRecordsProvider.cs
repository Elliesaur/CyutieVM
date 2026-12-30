using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Control;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>
/// Stores each activation as a linked record of the dynamic class and keeps the result apart from every record.
/// </summary>
internal sealed partial class SeparateResultRecordsProvider : IActivationForm, IClaimsRun
{
    public const string Name = "answer-apart-records";

    public const string StackName = "answer-on-a-stack";

    /// <summary>The number of locations in the chain. The records of a build's nesting fit inside it.</summary>
    public const string ChainLocations = "chain-locations";

    /// <summary>The number of locations in the widest record.</summary>
    public const string RecordSize = "record-size";

    private const string DynamicChain = "a-chain-of-the-dynamic-class";
    private const string ProgramHomes = "at-homes-the-program-draws";
    private const string OwnLocation = "in-a-location-of-its-own";
    private const string OwnStack = "on-a-stack-of-its-own";

    private const string StackSlots = "stack-slots";

    private const string StackRun = "answerStack";

    private const string RecordOrigin = "record-origin";

    private const string ReservedLow = "reserved-low";

    private const string ChainCeiling = "chain-ceiling";

    private const string InputFold = "input-fold";

    private const string ResultLocation = "answerHeldApart";

    private const string InputBase = "input-base";
    private const string InputStride = "input-stride";

    private const string TakenLocation = "recordsTaken";

    private const string RunningLocation = "recordRunning";

    private const string FieldRoutine = "fieldOfARecord";
    private const string CutsRoutine = "cutsARecord";
    private const string FitsRoutine = "fitsARecord";
    private const string EndsRoutine = "endsAChain";
    private const string HomesRoutine = "homeOfAnInput";

    private const int LeastRecords = 16;

    private const int RecordSpan = 16;

    private const int LeastTemporaries = 64;

    private const int PreservedWithin = 32;

    private const int LeastStack = 8;

    private const int StackSpan = 3;

    private const int PushCost = 2;

    private const int PeekCost = 2;

    private const int Fields = 3;

    private const int PreservedSpan = 2;

    private const int ReservedSpan = 4;

    private const int InputSpan = 4;

    private const int LeastOrigin = 1;

    private const int OriginSpan = 16;

    private const int LeastInputs = 4;

    private const int InputsSpan = 4;

    private const int WidestStride = 2;

    private const int EnterCost = 14;

    private const int BeginCost = 1;

    private const int LeaveCost = 10;

    private const int ReturnedCost = 2;

    private const int PreservedCost = 3;

    private const int AddressCost = 1;

    private const int ReadCost = 3;

    private const int WriteCost = 3;

    private const ulong Domain = 0x41_4E_53_41_50_41_52_54UL;

    private static readonly MeaningType Word = Activations.Word;

    private readonly bool _stacked;

    public SeparateResultRecordsProvider()
        : this(false)
    {
    }

    public SeparateResultRecordsProvider(bool stacked)
    {
        _stacked = stacked;
    }

    public Requirement Requirement => Requirement.Activation;

    public string Form => _stacked ? StackName : Name;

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
        var ceiling = store.Bound(LifetimeClass.Dynamic, held);
        var temporaries = store.Bound(LifetimeClass.Temporary, held);
        var extent = Activations.ExtentOf(chosenSoFar);
        var free = extent.FreeOf(
            Requirement.Activation,
            LifetimeClass.Dynamic,
            chosenSoFar,
            chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters);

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
        var inputs = reserved + (int)(words.Next() % InputSpan);
        var placed = Widened(
            Math.Max(LeastInputs, chosenSoFar.Set.Needed.Inputs) + (int)(words.Next() % InputsSpan));
        var stride = 1 + (int)(words.Next() % WidestStride);
        var values = Activations.PickValues(
            inputs + ((long)placed * stride),
            chosenSoFar.Set.Needed.Locations(LifetimeClass.Activation),
            words);

        var size = values.Base + values.Count;
        var least = Math.Max(
            LeastChained(chosenSoFar.Set, size), ClaimsFor(LifetimeClass.Dynamic, chosenSoFar.Set));

        var origin = Extents.OriginInside(free, least, LeastOrigin, OriginSpan, words);
        var chained = Chained(least, bound, words, free, origin, Pointing(size, chosenSoFar.Set));
        var slots = _stacked ? LeastStack << (int)(words.Next() % StackSpan) : 0;

        var parameters = FormParameters.None
            .WithChoice(Activations.RecordLocation, DynamicChain)
            .WithChoice(Activations.PassesInputs, ProgramHomes)
            .WithChoice(Activations.PassesResult, _stacked ? OwnStack : OwnLocation)
            .WithChoice(Activations.Conventions, Activations.PerProgram)
            .WithNumber(Activations.ActivationBound, bound)
            .WithNumber(Activations.Preserved, preserved)
            .WithNumber(Activations.Ceiling, ceiling)
            .WithNumber(Activations.InputHomes, placed)
            .WithNumber(RecordOrigin, origin)
            .WithNumber(RecordSize, size)
            .WithNumber(ChainLocations, chained)
            .WithNumber(ChainCeiling, origin + chained)
            .WithNumber(StackSlots, slots)
            .WithNumber(ReservedLow, reserved)
            .WithNumber(Activations.LinkAt, fields[0])
            .WithNumber(Activations.ReturnAt, fields[1])
            .WithNumber(Activations.SizeAt, fields[2])
            .WithNumber(InputFold, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(Activations.PreservedAt, preservedAt)
            .WithNumber(Activations.PreservedFrom, (long)(words.Next() % (PreservedWithin - PreservedSpan)))
            .WithNumber(InputBase, inputs)
            .WithNumber(InputStride, stride)
            .WithNumber(Activations.ValueBase, values.Base)
            .WithNumber(Activations.ValueCount, values.Count);

        // One run is claimed from the first free position to the end of the chain. No later form can then get a
        // position below the origin or inside the chain.
        parameters = ClaimedRun.Claiming(
            parameters, LifetimeClass.Dynamic, free.From, origin - free.From + chained);

        parameters = CallProtocols.AddProtocol(parameters, words, chosenSoFar);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    /// <summary>Returns the minimum number of locations the required nesting needs in the chain.</summary>
    public static long LeastChained(RequirementSet set, long widest)
    {
        var nesting = Math.Min(set.ActivationBound, set.Needed.Nested);
        var record = Pointing(widest, set);

        return nesting < ProgramFacts.UnboundedActivation
            ? Math.Max(nesting, LeastRecords) * record
            : Math.Max(Extents.NestedWhereUnbounded * record, Extents.Recursing);
    }

    private static long WidestChoice(RequirementSet set)
    {
        var reserved = Fields + PreservedSpan + ReservedSpan - 1;
        var inputs = reserved + InputSpan - 1;
        var placed = Widened(Math.Max(LeastInputs, set.Needed.Inputs) + InputsSpan - 1);

        return Activations.WidestValues(
            inputs + ((long)placed * WidestStride), set.Needed.Locations(LifetimeClass.Activation));
    }

    private static int Widened(int least)
    {
        var width = 1;
        while (width < least) width <<= 1;

        return width;
    }

    private static long Pointing(long widest, RequirementSet set)
    {
        return widest + AddressableRun.Sizing(set.Needed.AddressedPositions);
    }

    private static long Chained(
        long least, int bound, WordStream words, (long From, long Locations) free, long origin, long widest)
    {
        var room = free.From + free.Locations - origin;
        var chained = Math.Min(least + (long)(words.Next() % (ulong)(RecordSpan * widest)), room);

        return chained >= least
            ? chained
            : throw new FormCompositionException(
                $"This form needs a chain of at least {least} locations because its widest record has {widest} and "
                + $"this build's activations nest {bound} deep. The granting form leaves only {room} of the "
                + $"{free.Locations} positions free from {free.From} in the dynamic class above {origin}.");
    }

    /// <summary>
    /// Returns the smallest number of positions of the dynamic class that the chain this form claims needs.
    /// </summary>
    public long ClaimsFor(LifetimeClass lifetime, RequirementSet set)
    {
        return lifetime is LifetimeClass.Dynamic ? LeastChained(set, WidestChoice(set)) : 0;
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        var preserved = (int)parameters.Number(Activations.Preserved) * PreservedCost;

        return new Dictionary<ENodeOp, int>
        {
            [ENodeOp.Call] = EnterCost + BeginCost + preserved,
            [ENodeOp.Return] = LeaveCost + (_stacked ? PushCost + PeekCost : ReturnedCost) + preserved,
            [ENodeOp.FrameAddr] = Math.Max(AddressCost, Math.Max(ReadCost, WriteCost))
        };
    }

    public RunningRecord RunningRecordOf(FormParameters parameters)
    {
        return new RunningRecord
        {
            Lifetime = LifetimeClass.Dynamic,
            From = parameters.Number(RecordOrigin),
            To = parameters.Number(ChainCeiling),
            RecordIn = RunningLocation,
            Origin = 0,
            WidthAt = parameters.Number(Activations.SizeAt),
            Fields = parameters.Number(ReservedLow),
            LinkAt = parameters.Number(Activations.LinkAt),
            DepthIn = TakenLocation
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
        if (program.Parameters.Count > placed)
            throw new EmissionException(
                $"The Activation form '{Name}' has homes for {placed} inputs in one record but program {program.Id} "
                + $"receives {program.Parameters.Count}.");

        return program.AddressedPositions > 0
            ? (int)parameters.Number(RecordSize) + program.AddressedPositions
            : (int)parameters.Number(Activations.ValueBase) + Activations.LocalFor(program);
    }

    public int LiveValues(FormParameters parameters)
    {
        return (int)parameters.Number(Activations.ValueCount);
    }

    public MeaningValue WriteTake(
        ApiMethod takes,
        IReadOnlyList<ApiMethod> locations,
        long named,
        int position,
        IEngineTarget target,
        FormParameters parameters) =>
        Activations.WriteTake(takes, locations, named, position, target, parameters, Name);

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

        var placed = (int)parameters.Number(Activations.InputHomes);
        var passed = Activations.PassedInputs(invocation);
        if (passed.Count > placed)
            throw new EmissionException(
                $"The Activation form '{Name}' has homes for {placed} inputs in one record but this invocation passes "
                + $"{passed.Count}.");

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
}
