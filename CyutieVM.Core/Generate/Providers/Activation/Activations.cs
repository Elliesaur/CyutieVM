using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>Names what every Activation form publishes and the routines an invocation is reached through.</summary>
internal static class Activations
{
    internal const string SizeAt = "size-at";

    internal const string LinkAt = "link-at";

    internal const string ReturnAt = "return-at";

    internal const string PreservedFrom = "preserved-from";

    internal const string PreservedAt = "preserved-at";

    /// <summary>The name under which invocation, return and input routines are published.</summary>
    public const string ActivationRecords = "activation-records";

    public const string ActivationValues = "activation-values";

    /// <summary>The name under which the Store form publishes reading and writing one location.</summary>
    public const string AddressableLocations = "addressable-locations";

    /// <summary>The name under which the Extent and lifetime form publishes a run of the dynamic class.</summary>
    public const string ExtentGrant = "grants-an-extent";

    /// <summary>The maximum activation nesting depth. It is checked before a record is taken.</summary>
    public const string ActivationBound = "activation-bound";

    /// <summary>The number of locations a callee preserves. It is zero at a bound of one.</summary>
    public const string Preserved = "preserved-locations";

    public const string RecordLocation = "records-held-in";

    public const string PassesInputs = "inputs-conveyed";

    public const string PassesResult = "answer-conveyed";

    /// <summary>Whether each program has its own input homes or every activation shares one shape.</summary>
    public const string Conventions = "conventions";

    /// <summary>The number of input positions this form gives a home of their own.</summary>
    public const string InputHomes = "inputs-placed";

    public const string ValueCount = "values-held";

    public const string ValueBase = "value-base";

    /// <summary>The number of locations in the class a record belongs to.</summary>
    public const string Ceiling = "record-ceiling";

    public const string PerProgram = "per-program";

    /// <summary>All programs share one input shape.</summary>
    public const string Shared = "shared";

    public const string EntersRoutine = "activationEnters";

    public const string PassInputRoutine = "activationConveys";

    public const string TakesRoutine = "activationTakes";

    public const string BeginsRoutine = "activationBegins";

    public const string ReturnsRoutine = "activationAnswers";

    public const string LeavesRoutine = "activationLeaves";

    public const string ReturnedRoutine = "activationAnswered";

    public const string LiveRoutine = "activationHolds";

    public const string StoreRoutine = "activationKeeps";

    public const string AddressesRoutine = "activationAddresses";

    /// <summary>The bound at which nothing is invoked and no preservation is emitted.</summary>
    public const int Alone = 1;

    private const long LeastAddressable = 16L * AddressableRun.Positions;

    private const int UnboundedShares = 32;

    private const int AddressableSpan = 17;

    private const int LeastValues = 4;

    private const int ValuesSpan = 4;

    private const int ValueGap = 4;

    public static MeaningType Word => WordMasks.Word;

    public static IReadOnlyList<MeaningValue> PassedInputs(MeaningOp invocation)
    {
        if (invocation.EnteredBy is not { } names) return invocation.Operands;

        List<MeaningValue> passed = [];
        for (var at = 0; at < invocation.Operands.Count; at++)
            if (at != names)
                passed.Add(invocation.Operands[at]);

        return passed;
    }

    /// <summary>Returns the number of values a program keeps for the lifetime of an activation.</summary>
    public static int LocalFor(MeaningProgram program)
    {
        var held = 0;
        foreach (var value in program.Stored())
            if (value.Lifetime is LifetimeClass.Activation)
                held++;

        return held;
    }

    /// <summary>Throws if no provider implements the Extent form a description chose.</summary>
    public static IExtentAndLifetimeForm ExtentOf(FormDescription description)
    {
        var chosen = description.Of(Requirement.ExtentAndLifetime);

        return FormCatalog.ProviderOf(chosen) as IExtentAndLifetimeForm
               ?? throw new FormCompositionException(
                   $"The Extent and lifetime form '{chosen.Form}' grants no extent. An Activation form cannot query "
                   + "where a run of a class may be placed.");
    }

    public static IReadOnlyList<ApiMethod> Records(EngineBuild build)
    {
        return build.ApiOf(Requirement.Activation).EntriesFor(ActivationRecords);
    }

    public static IReadOnlyList<ApiMethod> Locations(EngineBuild build)
    {
        return build.ApiOf(Requirement.Store).EntriesFor(AddressableLocations);
    }

    /// <summary>Declares the seven routines of the family.</summary>
    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(EntersRoutine, null, [Word, Word, Word]),
            target.DeclareRoutine(PassInputRoutine, null, [Word, Word, Word, Word]),
            target.DeclareRoutine(TakesRoutine, Word, [Word, Word]),
            target.DeclareRoutine(BeginsRoutine, null, [Word]),
            target.DeclareRoutine(ReturnsRoutine, null, [Word, Word]),
            target.DeclareRoutine(LeavesRoutine, null, []),
            target.DeclareRoutine(ReturnedRoutine, Word, [Word])
        ];
    }

    /// <summary>Declares the three routines through which a per-activation value is reached.</summary>
    public static IReadOnlyList<ApiMethod> DeclaredValues(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(LiveRoutine, Word, [Word, Word]),
            target.DeclareRoutine(StoreRoutine, null, [Word, Word, Word]),
            target.DeclareRoutine(AddressesRoutine, Word, [Word])
        ];
    }

    /// <summary>Writes the stored form of a value passed to or returned from a family routine at one site.</summary>
    public static MeaningValue Stored(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue word,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        return StoreSite.Carry(target, locations[StoreRoutines.Write], word, routine, site);
    }

    /// <summary>Writes the meaning of a stored value with the same key as <see cref="Stored" />.</summary>
    public static MeaningValue Uncarried(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue carried,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        return StoreSite.Uncarry(target, locations[StoreRoutines.Write], carried, routine, site);
    }

    /// <summary>Writes the value identifying a site from values both sides know.</summary>
    public static MeaningValue Site(IEngineTarget target, MeaningValue first, MeaningValue? second = null)
    {
        return StoredWords.Site(target, first, second);
    }

    public static long AddressableFor(RequirementSet set)
    {
        if (set.Needed.AddressedPositions == 0) return 0;

        var nesting = Math.Min(set.ActivationBound, set.Needed.Nested);
        var run = AddressableRun.Sizing(set.Needed.AddressedPositions);

        return nesting < ProgramFacts.UnboundedActivation
            ? Math.Max(LeastAddressable, (long)nesting * run)
            : Extents.NestedWhereUnbounded * (run / UnboundedShares);
    }

    public static long PickAddressable(long room, RequirementSet set, WordStream words, string form)
    {
        var needed = AddressableFor(set);
        if (needed == 0) return 0;

        var above = (long)(words.Next() % AddressableSpan) * AddressableRun.Sizing(set.Needed.AddressedPositions);
        if (room < needed)
            throw new FormCompositionException(
                $"The Activation form '{form}' needs a run of at least {needed} positions for the activations that "
                + $"point into their own storage but the granting form leaves {room} positions of the dynamic class "
                + "free.");

        return needed + Math.Min(above, (room - needed) / AddressableRun.Share);
    }

    /// <summary>Returns the widest run of values <see cref="PickValues" /> places above a given position.</summary>
    public static long WidestValues(long above, int needed)
    {
        return above + ValueGap - 1 + Math.Max(LeastValues, needed) + ValuesSpan - 1;
    }

    public static (long Base, long Count) PickValues(long above, int needed, WordStream words)
    {
        if (above < 0)
            throw new ArgumentOutOfRangeException(
                nameof(above), above, "A record's values begin at a position within that record or past it.");
        if (needed < 0)
            throw new ArgumentOutOfRangeException(
                nameof(needed), needed, "The number of values a program has for one activation cannot be negative.");

        return (above + (long)(words.Next() % ValueGap),
            Math.Max(LeastValues, needed) + (long)(words.Next() % ValuesSpan));
    }

    public static MeaningValue Reading(
        ApiMethod reads, LifetimeClass lifetime, MeaningValue position, IEngineTarget target)
    {
        return StoreSite.Read(target, reads, target.Constant(Word, StoredClasses.Ordinal(lifetime)), position);
    }

    public static void Writing(
        ApiMethod writes,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue word,
        IEngineTarget target)
    {
        StoreSite.Write(target, writes, target.Constant(Word, StoredClasses.Ordinal(lifetime)), position, word);
    }

    public static MeaningValue ReadingStored(
        IReadOnlyList<ApiMethod> locations,
        LifetimeClass lifetime,
        MeaningValue position,
        IEngineTarget target,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        return StoreSite.ReadStored(
            target,
            locations[StoreRoutines.Read],
            locations[StoreRoutines.Write],
            target.Constant(Word, StoredClasses.Ordinal(lifetime)),
            position,
            routine,
            site);
    }

    public static void WritingStored(
        IReadOnlyList<ApiMethod> locations,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue carried,
        IEngineTarget target,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        StoreSite.WriteStored(
            target,
            locations[StoreRoutines.Write],
            target.Constant(Word, StoredClasses.Ordinal(lifetime)),
            position,
            carried,
            routine,
            site);
    }

    public static void AssertAddress(int at, string form)
    {
        if (at >= 0 && at < AddressableRun.Most) return;

        throw new EmissionException(
            $"The Activation form '{form}' supports {AddressableRun.Most} positions pointed into by one activation "
            + $"and this address names position {at}.");
    }

    public static void AssertAddressableRun(int pointed, string form)
    {
        if (pointed >= 0 && pointed <= AddressableRun.Most) return;

        throw new EmissionException(
            $"The Activation form '{form}' supports a run of at most {AddressableRun.Most} positions for one "
            + $"activation to point into but this invocation needs {pointed}.");
    }

    public static void AssertValue(int at, int held, string form)
    {
        if (at >= 0 && at < held) return;

        throw new EmissionException(
            $"The Activation form '{form}' holds {held} values of one activation in a record but this one is at "
            + $"position {at}.");
    }

    public static void AssertPosition(long position, string what, string form)
    {
        if (position >= 0) return;

        throw new EmissionException(
            $"The Activation form '{form}' identifies {what} by a position but {position} is not a position.");
    }

    public static void AssertExtent(int extent, string form)
    {
        if (extent >= 1) return;

        throw new EmissionException(
            $"The Activation form '{form}' places a record of {extent} locations but an activation has at least the "
            + "location of its return position.");
    }

    /// <summary>Chooses the reserved fields of a record among positions that no preserved location uses.</summary>
    public static long[] PickFields(
        int reserved, int preservedAt, int preserved, int fields, WordStream words)
    {
        List<long> free = [];
        for (var position = 0; position < reserved; position++)
            if (position < preservedAt || position >= preservedAt + preserved)
                free.Add(position);

        if (free.Count < fields)
            throw new ArgumentException(
                $"A record that reserves {reserved} positions and preserves {preserved} from {preservedAt} leaves "
                + $"{free.Count} for {fields} fields.",
                nameof(reserved));

        var chosen = new long[fields];
        for (var at = 0; at < fields; at++)
        {
            var taken = (int)(words.Next() % (ulong)free.Count);
            chosen[at] = free[taken];
            free.RemoveAt(taken);
        }

        return chosen;
    }

    internal static void WriteEntering(
        IEngineTarget target,
        ApiMethod enters,
        ApiMethod field,
        ApiMethod cuts,
        ApiMethod fits,
        IReadOnlyList<ApiMethod> locations,
        ApiState taken,
        ApiState running,
        FormParameters parameters,
        Action<MeaningValue, MeaningValue>? laysOut = null,
        bool keepsCaller = true)
    {
        var (size, returnTo) = target.Begin(enters);
        var out0 = target.Read(taken);
        var current = target.Read(running);
        var width = Take(target, field, locations, current, SizeAt, parameters);
        var next = target.Call(cuts, [out0, current, width])
                   ?? throw new EmissionException("A record position is an integer and this routine returned none.");

        var room = target.Call(fits, [next, size])
                   ?? throw new EmissionException("The room for a record is an integer and this routine returned none.");

        var deeper = WordMasks.Sum(target, out0, target.Constant(Word, 1));
        var within = WordMasks.AtMost(
            target, deeper, target.Constant(Word, parameters.Number(Activations.ActivationBound)));

        var over = target.Label();
        target.GoToWhen(WordMasks.Both(target, room, within), false, over);

        laysOut?.Invoke(next, size);
        if (keepsCaller) Put(target, field, locations, next, LinkAt, current, parameters);

        Put(target, field, locations, next, ReturnAt, returnTo, parameters);
        Put(target, field, locations, next, SizeAt, size, parameters);

        var preserved = (int)parameters.Number(Activations.Preserved);
        var from = parameters.Number(PreservedFrom);
        for (var at = 0; at < preserved; at++)
        {
            var held = Activations.ReadingStored(
                locations, LifetimeClass.Temporary, target.Constant(Word, from + at), target, enters, Activations.Site(target, target.Constant(Word, at)));

            Activations.WritingStored(
                locations,
                LifetimeClass.Dynamic,
                At(target, field, next, target.Constant(Word, parameters.Number(PreservedAt) + at)),
                held,
                target, enters, Activations.Site(target, target.Constant(Word, at)));
        }

        target.Write(taken, deeper);
        target.Write(running, next);
        target.Return(null);

        target.Mark(over);
        EngineRefusal.Raise(target, EngineRefusal.NoActivationRoom);
        target.End();
    }

    internal static void WriteLeaving(
        IEngineTarget target,
        ApiMethod leaves,
        ApiMethod field,
        ApiMethod ends,
        IReadOnlyList<ApiMethod> locations,
        ApiMethod lands,
        ApiState taken,
        ApiState running,
        FormParameters parameters,
        Func<MeaningValue, MeaningValue>? finds = null)
    {
        target.Begin(leaves);
        var current = target.Read(running);
        var link = finds?.Invoke(current) ?? Take(target, field, locations, current, LinkAt, parameters);
        var returnTo = Take(target, field, locations, current, ReturnAt, parameters);

        var preserved = (int)parameters.Number(Activations.Preserved);
        var from = parameters.Number(PreservedFrom);
        for (var at = 0; at < preserved; at++)
        {
            var held = Activations.ReadingStored(
                locations,
                LifetimeClass.Dynamic,
                At(target, field, current, target.Constant(Word, parameters.Number(PreservedAt) + at)),
                target, leaves, Activations.Site(target, target.Constant(Word, at)));

            Activations.WritingStored(
                locations, LifetimeClass.Temporary, target.Constant(Word, from + at), held, target, leaves, Activations.Site(target, target.Constant(Word, at)));
        }

        var ended = target.Call(ends, [link])
                    ?? throw new EmissionException("An end is an integer and this routine returned none.");

        var out0 = target.Read(taken);
        target.Write(taken, target.Compute(MeaningEffect.Subtract, Word, [out0, target.Constant(Word, 1)]));
        target.Write(
            running,
            WordMasks.Either(
                target,
                WordMasks.Both(target, current, ended),
                WordMasks.Both(target, link, WordMasks.Not(target, ended))));

        target.Call(lands, [returnTo]);
        target.Return(null);
        target.End();
    }

    internal static MeaningValue Take(
        IEngineTarget target,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue record,
        string at,
        FormParameters parameters,
        int past = 0)
    {
        return Activations.Reading(
            locations[StoreRoutines.Read],
            LifetimeClass.Dynamic,
            At(target, field, record, target.Constant(Word, parameters.Number(at) + past)),
            target);
    }

    internal static void Put(
        IEngineTarget target,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue record,
        string at,
        MeaningValue word,
        FormParameters parameters,
        int past = 0)
    {
        Activations.Writing(
            locations[StoreRoutines.Write],
            LifetimeClass.Dynamic,
            At(target, field, record, target.Constant(Word, parameters.Number(at) + past)),
            word,
            target);
    }

    internal static MeaningValue At(
        IEngineTarget target, ApiMethod field, MeaningValue record, MeaningValue offset)
    {
        return target.Call(field, [record, offset])
               ?? throw new EmissionException("A location is an integer and this routine returned none.");
    }

    internal static void WriteReturn(
        IReadOnlyList<ApiMethod> records,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue? result,
        MeaningValue named,
        IEngineTarget target)
    {
        if (result is not null)
            target.Call(
                records[ActivationRoutines.SetResult],
                [
                    Activations.Stored(
                        target,
                        locations,
                        result,
                        records[ActivationRoutines.SetResult],
                        Activations.Site(target, named)),
                    named
                ]);

        target.Call(records[ActivationRoutines.Leave], []);
    }

    internal static void WriteHolds(
        ApiMethod keeps,
        IReadOnlyList<ApiMethod> locations,
        int at,
        long site,
        MeaningValue word,
        IEngineTarget target,
        int liveValues, string form)
    {
        Activations.AssertValue(at, liveValues, form);

        target.Call(
            keeps,
            [
                target.Constant(Word, at),
                Activations.Stored(
                    target,
                    locations,
                    word,
                    keeps,
                    Activations.Site(target, target.Constant(Word, at), target.Constant(Word, site))),
                target.Constant(Word, site)
            ]);
    }

    internal static MeaningValue WriteLive(
        ApiMethod holds,
        IReadOnlyList<ApiMethod> locations,
        int at,
        long site,
        IEngineTarget target,
        int liveValues, string form)
    {
        Activations.AssertValue(at, liveValues, form);

        var carried = target.Call(holds, [target.Constant(Word, at), target.Constant(Word, site)])
                      ?? throw new EmissionException(
                          "A value of an activation is an integer and the routine that reads it returned none.");

        return Activations.Uncarried(
            target,
            locations,
            carried,
            holds,
            Activations.Site(target, target.Constant(Word, at), target.Constant(Word, site)));
    }

    internal static MeaningValue WriteResult(
        ApiMethod takesResult,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue returnTo,
        IEngineTarget target)
    {
        var kept = target.Call(takesResult, [returnTo])
                   ?? throw new EmissionException(
                       "A result is an integer and the routine that reads it returned none.");

        return Activations.Uncarried(target, locations, kept, takesResult, Activations.Site(target, returnTo));
    }

    internal static MeaningValue WriteTake(
        ApiMethod takes,
        IReadOnlyList<ApiMethod> locations,
        long named,
        int position,
        IEngineTarget target,
        FormParameters parameters, string form)
    {
        Activations.AssertPosition(named, "the program receiving the input", form);
        Activations.AssertPosition(position, "the input it receives", form);

        if (position >= (int)parameters.Number(Activations.InputHomes))
            throw new EmissionException(
                $"The Activation form '{form}' has homes for {parameters.Number(Activations.InputHomes)} inputs in one "
                + $"record but this one reads the input at position {position}.");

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
}
