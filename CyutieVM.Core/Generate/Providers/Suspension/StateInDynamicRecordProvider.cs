using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>
/// Keeps the state of a stopped activation in a record from the extent. The record's address names it.
/// </summary>
internal sealed partial class StateInDynamicRecordProvider : ISuspensionForm, IAllocatesRun
{
    public const string Name = "state-in-dynamic-record";

    /// <summary>The location with the end of the highest record as an offset from the start of the grant.</summary>
    public const string AllocatedAbove = "suspensionHandedAbove";

    /// <summary>
    ///     The location with the start of the lowest record as a distance back from the end of the grant.
    /// </summary>
    public const string AllocatedBelow = "suspensionHandedBelow";

    private const string RecordFromExtent = "a-record-obtained-from-the-extent";
    private const string RecordAddress = "the-record-s-own-address-folded";

    private const string DynamicOrigin = "dynamic-origin";

    private const string RecordRoom = "records-held";

    private const string RecordsFrom = "records-from";

    private const string AddressShift = "address-shift";

    private const string ReferenceWidth = "reference-width";

    private const string ReferenceStep = "reference-step";

    private const string ReferenceOrigin = "reference-origin";

    private const string NameFold = "name-fold";

    private const string Rotation = "name-turn";

    private const string ReferenceRun = "suspensionReferences";

    private const string PoolHead = "suspensionGivenBack";

    private const string PoolLinks = "suspensionGivenBackLinks";

    private const int Half = 32;

    private const long LowHalf = 0xFFFF_FFFFL;

    private const string RecordNameRoutine = "suspensionNamesTheRecord";

    private const string PlaceOfRoutine = "suspensionRecordPlaceOf";
    private const string RecordFieldRoutine = "suspensionRecordField";
    private const string ReferenceAtRoutine = "suspensionReferenceAt";
    private const string AllocateRecordRoutine = "suspensionObtainsARecord";
    private const string AllocateRoutine = "suspensionHandsARecordOut";
    private const string FreeRecordRoutine = "suspensionGivesTheRecordBack";

    private const ulong Domain = 0x53_55_53_50_52_45_43_44UL;

    private const int ReservedFields = 5;

    private const int ReservedReferences = 3;

    private const int LeastWords = 8;

    private const int WordSpan = 16;

    private const int LeastReferenceBits = 1;

    private const int ReferenceBitSpan = 2;

    private const int Places = 64;

    private static readonly MeaningType Word = Suspensions.Word;

    public Requirement Requirement => Requirement.Suspension;

    public string Form => Name;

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

        var references = 1 << (LeastReferenceBits + (int)(words.Next() % ReferenceBitSpan));
        var referenceWidth = references + ReservedReferences;
        var referencePlaces = Suspensions.PickPositions(Above(references, referenceWidth), ReservedReferences, words);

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
            .WithNumber(Suspensions.SavedReferences, references)
            .WithNumber(Suspensions.RecordWidth, width)
            .WithNumber(Suspensions.SaveStep, step)
            .WithNumber(Suspensions.SaveOrigin, origin)
            .WithNumber(Suspensions.PositionAt, reserved[0])
            .WithNumber(Suspensions.ClaimAt, reserved[1])
            .WithNumber(Suspensions.StatusAt, reserved[2])
            .WithNumber(Suspensions.VersionAt, reserved[3])
            .WithNumber(Suspensions.FlagsAt, reserved[4])
            .WithNumber(Suspensions.ResultAt, referencePlaces[0])
            .WithNumber(Suspensions.ContinuationAt, referencePlaces[1])
            .WithNumber(Suspensions.StateAt, referencePlaces[2])
            .WithNumber(Suspensions.ClaimValue, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(Suspensions.ReferenceLocations, spanned * referenceWidth)
            .WithNumber(ReferenceWidth, referenceWidth)
            .WithNumber(ReferenceStep, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(ReferenceOrigin, (long)(words.Next() % (ulong)references))
            .WithNumber(DynamicOrigin, extent.AddressOf(LifetimeClass.Dynamic, 0, granted))
            .WithNumber(RecordsFrom, from)
            .WithNumber(RecordRoom, spanned)
            .WithNumber(AddressShift, shift)
            .WithNumber(NameFold, unchecked((long)words.Next()))
            .WithNumber(Rotation, 1 + (long)(words.Next() % (Places - 1)));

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

    public int CountReferences(FormParameters parameters)
    {
        return (int)parameters.Number(Suspensions.SavedReferences);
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
        return Suspensions.WriteSuspend(resumable, position, target, Name);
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
            resumable, locations, resumption, PositionOf(field, kept.Type, parameters), kept, target);
    }

    public MeaningValue WriteRecover(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        int field,
        MeaningType type,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Suspensions.WriteRecover(
            resumable, locations, resumption, PositionOf(field, type, parameters), type, target, Name);
    }

    public void WriteResume(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        Suspensions.WriteNothing(resumable, 5, resumption, target);
    }

    public void WriteGiveUp(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        Suspensions.WriteNothing(resumable, 6, resumption, target);
    }

    public MeaningValue WriteResumedThrough(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Suspensions.WriteOne(resumable, 7, resumption, target, Name);
    }

    public MeaningValue WriteCompletedThrough(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Suspensions.WriteOne(resumable, 8, resumption, target, Name);
    }

    private long PositionOf(int field, MeaningType type, FormParameters parameters)
    {
        if (type.IsReference)
        {
            Suspensions.AssertField(field, CountReferences(parameters), "host references", Name);

            return Suspensions.Stepped(
                field, parameters.Number(ReferenceStep), parameters.Number(ReferenceOrigin),
                parameters.Number(Suspensions.SavedReferences));
        }

        Suspensions.AssertField(field, CountValues(parameters), "words", Name);

        return Suspensions.PlaceOf(field, parameters);
    }

    private static int Widened(int least, out long shift)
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

    private static List<long> Above(int kept, int width)
    {
        List<long> free = [];
        for (var place = (long)kept; place < width; place++) free.Add(place);

        return free;
    }

    private static long Recorded(IExtentAndLifetimeForm extent, FormParameters granted, int width, RequirementSet set)
    {
        var room = extent.Granted(granted);
        var records = room / width;
        var least = Suspensions.RecordsFor(set);
        if (records >= least) return records;

        throw new FormCompositionException(
            $"The Suspension form '{Name}' places a record of {width} locations and the granting form allocates {room} "
            + $"positions of the dynamic class. That is room for {records} records but this build needs at least "
            + $"{least}.");
    }

    private static int WordsNeeded(RequirementSet set)
    {
        return Math.Max(LeastWords, Suspensions.WordsFor(set.Needed.Resumed));
    }
}
