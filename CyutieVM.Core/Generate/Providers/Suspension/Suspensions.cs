using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>The names and declarations that the Suspension forms share.</summary>
internal static class Suspensions
{
    public const string Resumable = "resumable";

    public const string ExtentGrant = "grants-an-extent";

    public const string StateLives = "state-lives-in";

    public const string ResumptionNames = "resumption-names";

    public const string Outstanding = "suspensions-outstanding";

    public const int FewestSlots = 16;

    /// <summary>The maximum number of slots in a fixed run. The largest proven bound rounds to it.</summary>
    public const int MostSlots = 1 << 14;

    /// <summary>The number of records an allocating form is granted when no bound on suspensions is proven.</summary>
    public const int MostRecords = 1 << 20;

    public const string SavedWords = "words-kept";

    public const string SavedReferences = "references-kept";

    /// <summary>The number of locations the values of one suspension occupy. It is a power of two.</summary>
    public const string RecordWidth = "record-width";

    /// <summary>The odd step by which the number of a saved value walks the positions of a record.</summary>
    public const string SaveStep = "kept-step";

    /// <summary>The position of the first saved value. The others are counted around the run from it.</summary>
    public const string SaveOrigin = "kept-origin";

    public const string PositionAt = "position-at";

    public const string ClaimAt = "taken-at";

    public const string StatusAt = "status-at";

    public const string VersionAt = "version-at";

    /// <summary>The field of the record with the framework's scheduling flags for a continuation.</summary>
    public const string FlagsAt = "flags-at";

    /// <summary>The reference location with the result a framework reads.</summary>
    public const string ResultAt = "answer-at";

    /// <summary>The reference location with the continuation a framework subscribed.</summary>
    public const string ContinuationAt = "continuation-at";

    /// <summary>The reference location with the value the continuation is passed.</summary>
    public const string StateAt = "state-at";

    public const string ReferenceLocations = "reference-locations";

    public const string ClaimValue = "taken-by";

    public const string StopsRoutine = "suspensionStops";

    public const string SavesRoutine = "suspensionKeeps";

    public const string RecoversRoutine = "suspensionRecovers";

    public const string ContainsRoutine = "suspensionHolds";

    public const string SavedRoutine = "suspensionHeld";

    public const string ResumesRoutine = "suspensionResumes";

    public const string FreeRoutine = "suspensionGivesUp";

    public const string ResumedThroughRoutine = "suspensionResumedThrough";

    public const string CompletedThroughRoutine = "suspensionCompletedThrough";

    public const string ResumptionInterface = "resumptionFace";

    public const string CompletionInterface = "completionFace";

    /// <summary>The saved value with the number of locations the resumed activation takes.</summary>
    public const int ExtentWord = 0;

    /// <summary>The saved value with the number of inputs of the resumed program.</summary>
    public const int InputsWord = 1;

    /// <summary>The saved value that names the program a resumption enters.</summary>
    public const int ProgramWord = 2;

    /// <summary>The saved value with the size of the run the resumed activation points into.</summary>
    public const int PointedWord = 3;

    /// <summary>The saved value with the first input. The others follow in order.</summary>
    public const int FirstInputWord = 4;

    public const long Pending = 0;

    public const long Succeeded = 1;

    /// <summary>The return position of an activation that nothing of the engine entered.</summary>
    public const long NothingReturnsTo = 0;

    /// <summary>The name a stop returns when this form has no further suspension.</summary>
    public const long Nothing = 0;

    private const long Turns = 64;

    public static MeaningType Word => WordMasks.Word;

    public static IReadOnlyList<string> Family { get; } =
    [
        StopsRoutine, SavesRoutine, RecoversRoutine, ContainsRoutine, SavedRoutine, ResumesRoutine, FreeRoutine,
        ResumedThroughRoutine, CompletedThroughRoutine
    ];

    public static IExtentAndLifetimeForm ExtentOf(FormDescription description)
    {
        var chosen = description.Of(Requirement.ExtentAndLifetime);

        return FormCatalog.ProviderOf(chosen) as IExtentAndLifetimeForm
               ?? throw new FormCompositionException(
                   $"The Extent and lifetime form '{chosen.Form}' grants no extent. A Suspension form has nothing to "
                   + "allocate a record from.");
    }

    public static ApiMethod Grants(EngineBuild build)
    {
        return build.ApiOf(Requirement.ExtentAndLifetime).EntryFor(ExtentGrant);
    }

    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(StopsRoutine, Word, [Word]),
            target.DeclareRoutine(SavesRoutine, null, [Word, Word, Word]),
            target.DeclareRoutine(RecoversRoutine, Word, [Word, Word]),
            target.DeclareRoutine(ContainsRoutine, null, [Word, Word, MeaningType.Reference]),
            target.DeclareRoutine(SavedRoutine, MeaningType.Reference, [Word, Word]),
            target.DeclareRoutine(ResumesRoutine, null, [Word]),
            target.DeclareRoutine(FreeRoutine, null, [Word]),
            target.DeclareRoutine(ResumedThroughRoutine, MeaningType.Reference, [Word]),
            target.DeclareRoutine(CompletedThroughRoutine, MeaningType.Reference, [Word])
        ];
    }

    public static (ApiShape Resumption, ApiShape Completion) DeclareInterfaces(IEngineTarget target)
    {
        return (
            target.DeclareInterface(FrameworkInterface.Resumption, ResumptionInterface, [Word]),
            target.DeclareInterface(FrameworkInterface.Completion, CompletionInterface, [Word]));
    }

    /// <summary>Returns the six members of both faces in the order their body writer reads them.</summary>
    public static IReadOnlyList<ApiMethod> GetInterfaceMembers(IEngineTarget target)
    {
        List<string> named = [];
        foreach (var (member, _, _) in ApiShape.Shapes(FrameworkInterface.Resumption))
            named.Add($"{ResumptionInterface}.{member}");

        foreach (var (member, _, _) in ApiShape.Shapes(FrameworkInterface.Completion))
            named.Add($"{CompletionInterface}.{member}");

        List<ApiMethod> members = [];
        foreach (var name in named)
        {
            ApiMethod? found = null;
            foreach (var routine in target.Routines)
                if (string.Equals(routine.Name, name, StringComparison.Ordinal))
                    found = routine;

            members.Add(
                found ?? throw new EmissionException(
                    $"No routine called '{name}' was declared and a framework face has no member to write."));
        }

        return members;
    }

    public static int WordsFor(int held)
    {
        if (held >= 0) return FirstInputWord + held;

        throw new ArgumentOutOfRangeException(
            nameof(held), held, "The number of inputs and values of a program cannot be negative.");
    }

    public static void WriteReentry(
        IEngineTarget target,
        ActivationAccess access,
        MeaningValue named,
        Func<int, MeaningValue> saved,
        int kept,
        Func<int, ApiMethod, MeaningValue, MeaningValue> recovered)
    {
        if (kept < FirstInputWord)
            throw new ArgumentOutOfRangeException(
                nameof(kept),
                kept,
                "A suspension keeps at least the extent, the input count, the program and the run.");

        var extent = saved(ExtentWord);
        var inputs = saved(InputsWord);
        var pointed = saved(PointedWord);

        // A resumed program reads its run as zero like the locals of a method entered again.
        target.Call(
            access.Records[ActivationRoutines.Enter], [extent, target.Constant(Word, NothingReturnsTo), pointed]);

        var landed = target.Label();
        for (var at = 0; at < kept - FirstInputWord; at++)
        {
            target.GoToWhen(
                WordMasks.AtMost(target, inputs, target.Constant(Word, at)), true, landed);

            var position = target.Constant(Word, at);
            access.WritePassStoredInput(
                target,
                named,
                position,
                recovered(
                    FirstInputWord + at, access.Records[ActivationRoutines.PassInput],
                    Activations.Site(target, named, position)));
        }

        target.Mark(landed);
        target.Call(access.Records[ActivationRoutines.Begin], [named]);
    }

    public static long Masked(long places)
    {
        if (places >= 1 && places < Turns) return (1L << (int)places) - 1;

        throw new ArgumentOutOfRangeException(
            nameof(places), places, "A run of bits is at least one bit and shorter than the whole value.");
    }

    /// <summary>Returns where a numbered field is in a run whose length must be a power of two.</summary>
    public static long Stepped(int field, long step, long origin, long run)
    {
        return unchecked(field * step + origin) & (run - 1);
    }

    public static long PlaceOf(int field, FormParameters parameters)
    {
        return Stepped(
            field, parameters.Number(SaveStep), parameters.Number(SaveOrigin), parameters.Number(RecordWidth));
    }

    public static MeaningValue WriteSuspend(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue position,
        IEngineTarget target,
        string form)
    {
        return target.Call(resumable[SuspensionRoutines.Stop], [position])
               ?? throw new EmissionException(
                   $"The Suspension form '{form}' names a resumption by a value and its stop returned none.");
    }

    public static void WriteKeep(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        long place,
        MeaningValue kept,
        IEngineTarget target)
    {
        var keeps = resumable[kept.Type.IsReference ? 3 : 1];
        target.Call(
            keeps,
            [
                resumption,
                target.Constant(Word, place),
                kept.Type.IsReference
                    ? kept
                    : Activations.Stored(
                        target, locations, kept, keeps, Activations.Site(target, resumption, target.Constant(Word, place)))
            ]);
    }

    public static MeaningValue WriteRecover(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        long place,
        MeaningType type,
        IEngineTarget target,
        string form)
    {
        var recovers = resumable[type.IsReference ? 4 : 2];
        var recovered = target.Call(recovers, [resumption, target.Constant(Word, place)])
                        ?? throw new EmissionException(
                            $"The Suspension form '{form}' reads a saved value back and the routine returned none.");

        return type.IsReference
            ? recovered
            : Activations.Uncarried(
                target, locations, recovered, recovers, Activations.Site(target, resumption, target.Constant(Word, place)));
    }

    public static MeaningValue WriteOne(
        IReadOnlyList<ApiMethod> resumable,
        int at,
        MeaningValue resumption,
        IEngineTarget target,
        string form)
    {
        return target.Call(resumable[at], [resumption])
               ?? throw new EmissionException(
                   $"The Suspension form '{form}' reads '{Family[at]}' for a value and it returned none.");
    }

    public static void WriteNothing(
        IReadOnlyList<ApiMethod> resumable,
        int at,
        MeaningValue resumption,
        IEngineTarget target)
    {
        target.Call(resumable[at], [resumption]);
    }

    /// <summary>Returns the number of slots a fixed run keeps for a set. It is a power of two.</summary>
    public static long SlotsFor(RequirementSet set)
    {
        long slots = FewestSlots;
        while (slots < (2L * set.SuspensionBound) + 2) slots <<= 1;

        return slots;
    }

    /// <summary>Returns the number of records granted to an allocating form for a set. It is a power of two.</summary>
    public static long RecordsFor(RequirementSet set)
    {
        return set.SuspensionBound > 0 ? SlotsFor(set) : MostRecords;
    }

    public static MeaningValue Reading(ApiMethod reads, MeaningValue position, IEngineTarget target)
    {
        return Activations.Reading(reads, LifetimeClass.Dynamic, position, target);
    }

    public static MeaningValue ReadingStored(
        IReadOnlyList<ApiMethod> locations,
        MeaningValue position,
        IEngineTarget target,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        return Activations.ReadingStored(locations, LifetimeClass.Dynamic, position, target, routine, site);
    }

    public static void WritingStored(
        IReadOnlyList<ApiMethod> locations,
        MeaningValue position,
        MeaningValue carried,
        IEngineTarget target,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        Activations.WritingStored(locations, LifetimeClass.Dynamic, position, carried, target, routine, site);
    }

    public static void Writing(
        ApiMethod writes, MeaningValue position, MeaningValue word, IEngineTarget target)
    {
        Activations.Writing(writes, LifetimeClass.Dynamic, position, word, target);
    }

    public static MeaningValue WriteRotateLeft(IEngineTarget target, MeaningValue value, long by)
    {
        if (by < 1 || by >= Turns)
            throw new ArgumentOutOfRangeException(
                nameof(by), by, "A rotation is between one bit and one short of a whole value.");

        var up = target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Word, by)]);
        var down = target.Compute(
            MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, Turns - by)]);

        return WordMasks.Either(target, up, down);
    }

    public static ulong RotateLeft(ulong value, long by)
    {
        return (value << (int)by) | (value >> (int)(Turns - by));
    }

    public static void AssertField(int field, int kept, string what, string form)
    {
        if (field >= 0 && field < kept) return;

        throw new EmissionException(
            $"The Suspension form '{form}' keeps {kept} {what} of one activation but {field} is not one of them.");
    }

    public static long[] PickPositions(IReadOnlyList<long> free, int fields, WordStream words)
    {
        if (free.Count < fields)
            throw new FormCompositionException(
                $"A record leaves {free.Count} positions for the {fields} fields a suspension reserves. Two of them "
                + "would coincide.");

        List<long> left = [.. free];
        var chosen = new long[fields];
        for (var at = 0; at < fields; at++)
        {
            var taken = (int)(words.Next() % (ulong)left.Count);
            chosen[at] = left[taken];
            left.RemoveAt(taken);
        }

        return chosen;
    }
}
