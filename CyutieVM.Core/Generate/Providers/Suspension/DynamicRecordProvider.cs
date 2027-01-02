using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>Stores suspended state in a record obtained from the extent when an activation stops.</summary>
internal abstract partial class DynamicRecordProvider : ISuspensionForm, IAllocatesRun
{
    /// <summary>The location with the end of the highest record as an offset from the start of the grant.</summary>
    public const string AllocatedAbove = "suspensionHandedAbove";

    /// <summary>
    ///     The location with the start of the lowest record as a distance back from the end of the grant.
    /// </summary>
    public const string AllocatedBelow = "suspensionHandedBelow";

    private const string RecordFromExtent = "a-record-obtained-from-the-extent";
    private const string RecordAddress = "the-record-s-own-address-folded";

    protected const string DynamicOrigin = "dynamic-origin";

    protected const string RecordRoom = "records-held";

    protected const string RecordsFrom = "records-from";

    protected const string AddressShift = "address-shift";

    private const string NameFold = "name-fold";

    private const string Rotation = "name-turn";

    private const string PoolHead = "suspensionGivenBack";

    private const string PoolLinks = "suspensionGivenBackLinks";

    protected const int Half = 32;

    protected const long LowHalf = 0xFFFF_FFFFL;

    private const string RecordNameRoutine = "suspensionNamesTheRecord";

    private const string PlaceOfRoutine = "suspensionRecordPlaceOf";
    private const string RecordFieldRoutine = "suspensionRecordField";
    private const string AllocateRecordRoutine = "suspensionObtainsARecord";
    private const string AllocateRoutine = "suspensionHandsARecordOut";
    private const string FreeRecordRoutine = "suspensionGivesTheRecordBack";

    private const int ReservedFields = 2;

    private const int LeastWords = 8;

    private const int WordSpan = 16;

    private const int Places = 64;

    protected static readonly MeaningType Word = Suspensions.Word;

    public Requirement Requirement => Requirement.Suspension;

    public abstract string Form { get; }

    public string State => RecordFromExtent;

    public string Named => RecordAddress;

    public IReadOnlyCollection<string> Capabilities { get; } = [Suspensions.Resumable];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Activation, Activations.ActivationRecords),
        new FormNeed(Requirement.Store, Activations.AddressableLocations),
        new FormNeed(Requirement.ExtentAndLifetime, Suspensions.ExtentGrant)
    ];

    protected abstract ulong Domain { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);

        // The record must fit the extent, input count and inputs of every suspending program. A resumed program would
        // read a missing input from an unwritten field. The random choice only adds room.
        var kept = WordsNeeded(chosenSoFar.Set) + (int)(words.Next() % WordSpan);
        var width = Widened(kept + ReservedFields, out var shift);
        var step = unchecked((long)(words.Next() | 1UL));
        var origin = (long)(words.Next() % (ulong)width);
        var reserved = Suspensions.PickPositions(Free(kept, width, step, origin), ReservedFields, words);

        var extent = Suspensions.ExtentOf(chosenSoFar);
        var granted = chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters;
        var records = Recorded(extent, granted, width, chosenSoFar.Set);
        var from = extent.Bound(LifetimeClass.Dynamic, granted) - extent.Granted(granted);
        var spanned = (extent.Granted(granted) + width - 1) / width;

        var parameters = FormParameters.None
            .WithChoice(Suspensions.StateLives, RecordFromExtent)
            .WithChoice(Suspensions.ResumptionNames, RecordAddress)
            .WithNumber(Suspensions.Outstanding, records)
            .WithNumber(Suspensions.SavedWords, kept)
            .WithNumber(Suspensions.RecordWidth, width)
            .WithNumber(Suspensions.SaveStep, step)
            .WithNumber(Suspensions.SaveOrigin, origin)
            .WithNumber(Suspensions.PositionAt, reserved[0])
            .WithNumber(Suspensions.ClaimAt, reserved[1])
            .WithNumber(Suspensions.ClaimValue, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(DynamicOrigin, extent.AddressOf(LifetimeClass.Dynamic, 0, granted))
            .WithNumber(RecordsFrom, from)
            .WithNumber(RecordRoom, spanned)
            .WithNumber(AddressShift, shift)
            .WithNumber(NameFold, unchecked((long)words.Next()))
            .WithNumber(Rotation, 1 + (long)(words.Next() % (Places - 1)));

        parameters = Ticketed(parameters, chosenSoFar, words);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    /// <summary>
    /// Returns the size of the grant for the fewest records this form supports at the widest record chosen.
    /// </summary>
    public long AllocatedFor(RequirementSet set)
    {
        return Suspensions.RecordsFor(set) * (long)Widened(WordsNeeded(set) + WordSpan - 1 + ReservedFields, out _);
    }

    public int Outstanding(FormParameters parameters)
    {
        return (int)parameters.Number(Suspensions.Outstanding);
    }

    public int CountValues(FormParameters parameters)
    {
        return (int)parameters.Number(Suspensions.SavedWords);
    }

    public long Naming(long held, long position, FormParameters parameters)
    {
        return unchecked(
            (long)(Suspensions.RotateLeft(unchecked((ulong)held), parameters.Number(Rotation))
                   ^ (ulong)parameters.Number(NameFold)));
    }

    public long RecordIn(long name, FormParameters parameters)
    {
        return unchecked(
            (long)Suspensions.RotateLeft(
                unchecked((ulong)name) ^ (ulong)parameters.Number(NameFold),
                Places - parameters.Number(Rotation)));
    }

    public MeaningValue WriteSuspend(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue position,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Suspensions.WriteSuspend(resumable, position, target, Form);
    }

    public void WriteSave(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        int field,
        MeaningValue kept,
        IEngineTarget target,
        FormParameters parameters)
    {
        Suspensions.WriteKeep(
            resumable, locations, resumption, PositionOf(field, parameters), kept, target);
    }

    public MeaningValue WriteRecover(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        int field,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Suspensions.WriteRecover(
            resumable, locations, resumption, PositionOf(field, parameters), target, Form);
    }

    public void WriteResume(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        Suspensions.WriteNothing(resumable, SuspensionRoutines.Resume, resumption, target);
    }

    public void WriteGiveUp(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        Suspensions.WriteNothing(resumable, SuspensionRoutines.Free, resumption, target);
    }

    public MeaningValue WriteResumedThrough(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Suspensions.WriteOne(resumable, SuspensionRoutines.Resumption, resumption, target, Form);
    }

    /// <summary>Returns the routine that turns a word a collection reads at a position into the saved one.</summary>
    public virtual ApiMethod? OpensOf(IEngineTarget target)
    {
        return null;
    }

    /// <summary>Adds the numbers a form above this one makes its names and seals from.</summary>
    protected virtual FormParameters Ticketed(
        FormParameters parameters, FormDescription chosenSoFar, WordStream words)
    {
        return parameters;
    }

    private long PositionOf(int field, FormParameters parameters)
    {
        Suspensions.AssertField(field, CountValues(parameters), Form);

        return Suspensions.PlaceOf(field, parameters);
    }

    protected static int Widened(int least, out long shift)
    {
        var width = 1;
        shift = 0;
        while (width < least)
        {
            width <<= 1;
            shift++;
        }

        return width;
    }

    private static List<long> Free(int kept, int width, long step, long origin)
    {
        HashSet<long> taken = [];
        for (var field = 0; field < kept; field++)
            taken.Add(unchecked(field * step + origin) & (width - 1));

        List<long> free = [];
        for (var place = 0L; place < width; place++)
            if (!taken.Contains(place))
                free.Add(place);

        return free;
    }

    private long Recorded(IExtentAndLifetimeForm extent, FormParameters granted, int width, RequirementSet set)
    {
        var room = extent.Granted(granted);
        var records = room / width;
        var least = Suspensions.RecordsFor(set);
        if (records >= least) return records;

        throw new FormCompositionException(
            $"The Suspension form '{Form}' places a record of {width} locations and the granting form allocates {room} "
            + $"positions of the dynamic class. That is room for {records} records but this build needs at least "
            + $"{least}.");
    }

    private static int WordsNeeded(RequirementSet set)
    {
        return Math.Max(LeastWords, Suspensions.WordsFor(set.Needed.Resumed));
    }
}
