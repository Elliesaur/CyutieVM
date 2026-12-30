using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>
/// Keeps the state of a stopped activation in cells of a free slot. A resumption is named by its slot and position.
/// </summary>
internal sealed partial class FreeListStateProvider : ISuspensionForm, IClaimsRun, IFitsSet
{
    public const string Name = "state-off-a-free-list";

    private const string FreeListCells = "cells-taken-off-a-list-of-free-slots";
    private const string SlotTimesPosition = "the-slot-and-the-position-multiplied";

    private const string CellsOrigin = "cells-origin";

    private const string CellLocations = "cell-locations";

    private const string ReferenceWidth = "reference-width";

    private const string ReferenceStep = "reference-step";

    private const string ReferenceOrigin = "reference-origin";

    private const string PositionBits = "position-bits";

    private const string PositionFold = "position-fold";

    private const string SlotFold = "slot-fold";

    private const string Rotation = "name-turn";

    private const string NameFactor = "name-factor";

    private const string NameInverse = "name-inverse";

    private const string FreshLocation = "suspensionFresh";

    private const string TopLocation = "suspensionFreeTop";

    private const string FreeRun = "suspensionFreeSlots";

    private const string ReferenceRun = "suspensionReferences";

    private const string ClaimRun = "suspensionClaimedSlots";

    private const string ClaimHint = "suspensionClaimHint";

    private const string NamesRoutine = "suspensionNames";
    private const string SlotInRoutine = "suspensionSlotIn";
    private const string PositionInRoutine = "suspensionPositionIn";
    private const string PlaceOfRoutine = "suspensionPlaceOf";
    private const string SitsRoutine = "suspensionSits";
    private const string ReferenceSitsRoutine = "suspensionReferenceSits";
    private const string TakesRoutine = "suspensionTakesOffTheList";
    private const string StopsAtRoutine = "suspensionStopsInASlot";
    private const string ClaimsFromRoutine = "suspensionClaimsFromASlot";

    private const ulong Domain = 0x53_55_53_46_52_45_45_4CUL;

    private const int ReservedFields = 4;

    private const int ReservedReferences = 3;

    private const int LeastWords = 8;

    private const int WordSpan = 16;

    private const int LeastReferenceBits = 1;

    private const int ReferenceBitSpan = 2;

    private const int SlotDoublings = 1;

    private const int LeastOrigin = 1;

    private const int OriginSpan = 256;

    private const int LeastPositionBits = 33;

    private const int PositionBitSpan = 8;

    private const int Places = 64;

    private static readonly MeaningType Word = Suspensions.Word;

    public Requirement Requirement => Requirement.Suspension;

    public string Form => Name;

    public string State => FreeListCells;

    public string Named => SlotTimesPosition;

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
        var width = Widened(kept + ReservedFields);
        var step = unchecked((long)(words.Next() | 1UL));
        var origin = (long)(words.Next() % (ulong)width);
        var reserved = Suspensions.PickPositions(Free(kept, width, step, origin), ReservedFields, words);

        var references = 1 << (LeastReferenceBits + (int)(words.Next() % ReferenceBitSpan));
        var referenceWidth = references + ReservedReferences;
        var referenceStep = unchecked((long)(words.Next() | 1UL));
        var referencePlaces = Suspensions.PickPositions(Above(references, referenceWidth), ReservedReferences, words);

        var free = Suspensions.ExtentOf(chosenSoFar).FreeOf(
            Requirement.Suspension,
            LifetimeClass.Dynamic,
            chosenSoFar,
            chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters);

        // The claimed run is at least the floor the grant reserved for this form. A record narrower than the widest
        // choice leaves room above the cells.
        var claimed = ClaimsFor(LifetimeClass.Dynamic, chosenSoFar.Set);
        var cells = Extents.OriginInside(free, claimed, LeastOrigin, OriginSpan, words);
        var slots = Slotted(words, free, cells, width, chosenSoFar.Set);
        var bits = LeastPositionBits + (long)(words.Next() % PositionBitSpan);
        var factor = words.Next() | 1UL;

        var parameters = FormParameters.None
            .WithChoice(Suspensions.StateLives, FreeListCells)
            .WithChoice(Suspensions.ResumptionNames, SlotTimesPosition)
            .WithNumber(Suspensions.Outstanding, slots)
            .WithNumber(Suspensions.SavedWords, kept)
            .WithNumber(Suspensions.SavedReferences, references)
            .WithNumber(Suspensions.RecordWidth, width)
            .WithNumber(Suspensions.SaveStep, step)
            .WithNumber(Suspensions.SaveOrigin, origin)
            .WithNumber(Suspensions.ClaimAt, reserved[0])
            .WithNumber(Suspensions.StatusAt, reserved[1])
            .WithNumber(Suspensions.VersionAt, reserved[2])
            .WithNumber(Suspensions.FlagsAt, reserved[3])
            .WithNumber(Suspensions.ResultAt, referencePlaces[0])
            .WithNumber(Suspensions.ContinuationAt, referencePlaces[1])
            .WithNumber(Suspensions.StateAt, referencePlaces[2])
            .WithNumber(Suspensions.ClaimValue, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(Suspensions.ReferenceLocations, slots * referenceWidth)
            .WithNumber(ReferenceWidth, referenceWidth)
            .WithNumber(ReferenceStep, referenceStep)
            .WithNumber(ReferenceOrigin, (long)(words.Next() % (ulong)references))
            .WithNumber(CellsOrigin, cells)
            .WithNumber(CellLocations, cells + slots * width)
            .WithNumber(PositionBits, bits)
            .WithNumber(PositionFold, (long)(words.Next() & (ulong)Suspensions.Masked(bits)))
            .WithNumber(SlotFold, (long)(words.Next() & (ulong)Suspensions.Masked(Places - bits)))
            .WithNumber(Rotation, 1 + (long)(words.Next() % (Places - 1)))
            .WithNumber(NameFactor, unchecked((long)factor))
            .WithNumber(NameInverse, unchecked((long)Inverse(factor)));

        parameters = ClaimedRun.Claiming(parameters, LifetimeClass.Dynamic, cells, Math.Max(slots * width, claimed));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    /// <summary>
    ///     Returns the cells needed for the fewest suspensions this form supports at the widest record chosen.
    /// </summary>
    public long ClaimsFor(LifetimeClass lifetime, RequirementSet set)
    {
        return lifetime is LifetimeClass.Dynamic && Fits(set)
            ? Suspensions.SlotsFor(set) * (long)Widened(WordsNeeded(set) + WordSpan - 1 + ReservedFields)
            : 0;
    }

    /// <summary>Determines whether the set proves the bound on suspensions that a fixed run of slots needs.</summary>
    public bool Fits(RequirementSet set)
    {
        return set.SuspensionBound > 0;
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
        var bits = (int)parameters.Number(PositionBits);
        var low = (unchecked((ulong)position) ^ (ulong)parameters.Number(PositionFold))
                  & (ulong)Suspensions.Masked(bits);

        var high = (unchecked((ulong)held) ^ (ulong)parameters.Number(SlotFold))
                   & (ulong)Suspensions.Masked(Places - bits);

        return unchecked((long)(Suspensions.RotateLeft(low | (high << bits), parameters.Number(Rotation))
                               * (ulong)parameters.Number(NameFactor)));
    }

    public long RecordIn(long name, FormParameters parameters)
    {
        var bits = (int)parameters.Number(PositionBits);
        var turned = Suspensions.RotateLeft(
            unchecked((ulong)name * (ulong)parameters.Number(NameInverse)), Places - parameters.Number(Rotation));

        return unchecked((long)(((turned >> bits) ^ (ulong)parameters.Number(SlotFold))
                               & (ulong)Suspensions.Masked(Places - bits)));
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

    private static ulong Inverse(ulong factor)
    {
        var inverse = factor;
        for (var step = 0; step < 5; step++) inverse = unchecked(inverse * (2UL - (factor * inverse)));

        return inverse;
    }

    private static int WordsNeeded(RequirementSet set)
    {
        return Math.Max(LeastWords, Suspensions.WordsFor(set.Needed.Resumed));
    }

    private static int Widened(int least)
    {
        var width = 1;
        while (width < least) width <<= 1;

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

    private static long Slotted(
        WordStream words, (long From, long Locations) free, long origin, int width, RequirementSet set)
    {
        var room = free.From + free.Locations - origin;
        var least = Suspensions.SlotsFor(set);
        var slots = least << (int)(words.Next() % (SlotDoublings + 1));
        while (slots > least && slots * width > room) slots >>= 1;

        if (slots * width <= room) return slots;

        throw new FormCompositionException(
            $"The Suspension form '{Name}' has a run of {width} locations per suspension and this build needs at least "
            + $"{least} suspensions. The granting form leaves only {room} of the {free.Locations} positions free from "
            + $"{free.From} in the dynamic class above {origin}.");
    }
}
