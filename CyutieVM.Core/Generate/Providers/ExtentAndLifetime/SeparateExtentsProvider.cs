using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>Gives each lifetime class its own extent at its own origin.</summary>
internal sealed class SeparateExtentsProvider : IExtentAndLifetimeForm
{
    public const string Name = "separate-extents";

    private const string AddressableSpace = "addressable-space";

    private const string ExtentGrant = "grants-an-extent";

    private const string AddressOfRoutine = "addressOf";
    private const string GrantRoutine = "grant";
    private const string GrantedAtRoutine = "grantAt";
    private const string TakenAfterRoutine = "takenAfter";
    private const string RememberedAfterRoutine = "rememberedAfter";
    private const string RememberedSizeAfterRoutine = "rememberedSizeAfter";

    private const string Taken = "dynamicTaken";

    private const string RememberedAt = "rememberedAt";
    private const string RememberedSize = "rememberedSize";

    private const string RememberedRun = "dynamicRemembered";

    private const string Layout = "layout";
    private const string Reclaims = "reclaims";
    private const string FirstOrigin = "first-origin";
    private const string Stride = "extent-stride";
    private const string RunHeader = "run-header-locations";
    private const string RunCountAt = "run-count-at";
    private const string ReservedAbove = "activation-reserved-above";

    private const string PositionsOutside = "dynamic-held-outside";

    private const string Apart = "one-extent-each";

    private const string RemembersOne = "remembers-one-run";

    private const long HeaderLocations = 1;

    private const long CountAt = 0;

    private const int Half = 32;

    private const long LowHalf = 0xFFFF_FFFFL;

    private const ulong Domain = 0x41_50_41_52_54_45_58_54UL;

    private static readonly LifetimeClass[] Classes = Enum.GetValues<LifetimeClass>();

    private static readonly MeaningType Word = WordMasks.Word;

    public Requirement Requirement => Requirement.ExtentAndLifetime;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } = [AddressableSpace, ExtentGrant];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } = [];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        Dictionary<LifetimeClass, long> bounds = [];
        var widest = 0L;
        foreach (var lifetime in Classes)
        {
            bounds[lifetime] = Extents.Holding(lifetime, words, chosenSoFar.Set);
            if (SlotOf((long)lifetime) < Classes.Length - 1) widest = Math.Max(widest, bounds[lifetime]);
        }

        var parameters = FormParameters.None
            .WithChoice(Layout, Apart)
            .WithChoice(Reclaims, RemembersOne)
            .WithNumber(FirstOrigin, 1 + (long)(words.Next() % 255))
            .WithNumber(Stride, widest + 1 + (long)(words.Next() % 4096))
            .WithNumber(RunHeader, HeaderLocations)
            .WithNumber(RunCountAt, CountAt)
            .WithNumber(ReservedAbove, 3 + (long)(words.Next() % 64))
            .WithNumber(
                PositionsOutside, Extents.PositionsOutside(bounds[LifetimeClass.Dynamic], chosenSoFar.Set));

        foreach (var lifetime in Classes) parameters = parameters.WithNumber(Bounded(lifetime), bounds[lifetime]);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        parameters = StateHomes.AddHome(parameters, words, chosenSoFar);

        return new FormChoice(Requirement, Form, parameters);
    }

    public string Extent(LifetimeClass lifetime, FormParameters parameters)
    {
        return $"{Named(lifetime)}-extent";
    }

    public bool Separates(LifetimeClass lifetime, FormParameters parameters)
    {
        return true;
    }

    public int Bound(LifetimeClass lifetime, FormParameters parameters)
    {
        return (int)parameters.Number(Bounded(lifetime));
    }

    public long Granted(FormParameters parameters)
    {
        return Bound(LifetimeClass.Dynamic, parameters) - parameters.Number(PositionsOutside);
    }

    public (long From, long Locations) FreeOf(
        Requirement asking, LifetimeClass lifetime, FormDescription claimed, FormParameters parameters)
    {
        if (lifetime is not LifetimeClass.Dynamic)
            throw new FormCompositionException(
                $"The Extent and lifetime form '{Name}' grants runs of the dynamic extent alone. It has no run of the "
                + $"{Named(lifetime)} class outside a grant.");

        var held = parameters.Number(PositionsOutside);
        var from = ClaimedRun.Above(claimed, lifetime, claimed.Set.Needed.MemoryPositions);
        var reserved = ClaimedNeeds.After(asking, lifetime, claimed.Set);

        return from + reserved < held
            ? (from, held - reserved - from)
            : throw new FormCompositionException(
                $"The Extent and lifetime form '{Name}' has {held} positions in the dynamic extent outside its grant. "
                + $"The memory a level places there and the runs already claimed reach {from} and another {reserved} "
                + $"are reserved for the claimants chosen after {asking}.");
    }

    public long AddressOf(LifetimeClass lifetime, long position, FormParameters parameters)
    {
        var bound = Bound(lifetime, parameters);
        if (position < 0 || position >= bound)
            throw new ArgumentOutOfRangeException(
                nameof(position), position,
                $"The {Named(lifetime)} extent has {bound} locations and none at this position.");

        return parameters.Number(FirstOrigin) + (SlotOf((long)lifetime) * parameters.Number(Stride)) + position;
    }

    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        if (target.Isolates)
        {
            WriteExchangedReader(target, build, parameters);

            return;
        }

        var taken = target.DeclareState(Taken, Word);
        var at = target.DeclareState(RememberedAt, Word);
        var size = target.DeclareState(RememberedSize, Word);

        var addresses = target.DeclareRoutine(AddressOfRoutine, Word, [Word, Word]);
        var granted = target.DeclareRoutine(GrantedAtRoutine, Word, [Word, Word, Word, Word, Word]);
        var after = target.DeclareRoutine(TakenAfterRoutine, Word, [Word, Word, Word, Word, Word]);
        var remembers = target.DeclareRoutine(RememberedAfterRoutine, Word, [Word, Word, Word, Word, Word]);
        var sizes = target.DeclareRoutine(RememberedSizeAfterRoutine, Word, [Word, Word, Word, Word, Word]);
        var grants = target.DeclareRoutine(GrantRoutine, Word, [Word, Word]);

        WriteAddress(target, addresses, parameters);
        WriteGrantedAt(target, granted, parameters);
        WriteTakenAfter(target, after, parameters);
        WriteRememberedAfter(target, remembers);
        WriteRememberedSizeAfter(target, sizes);
        WriteGrant(target, grants, [granted, after, remembers, sizes], [taken, at, size]);

        build.Publish(
            Requirement.ExtentAndLifetime,
            EngineApi.Empty.Exposing(AddressableSpace, addresses).Exposing(ExtentGrant, grants));
    }

    public MeaningValue WriteAllocate(
        ApiMethod grants, MeaningValue locations, IEngineTarget target, FormParameters parameters)
    {
        var where = target.Call(grants, [locations, target.Constant(Word, 0)])
            ?? throw new EmissionException(
                "A grant returns where a run begins and this one returned nothing.");

        return target.Allocate(where);
    }

    public void WriteRelease(
        ApiMethod grants,
        MeaningValue allocated,
        MeaningValue locations,
        IEngineTarget target,
        FormParameters parameters)
    {
        target.Call(grants, [locations, allocated]);
        target.Release(allocated);
    }

    private static string Bounded(LifetimeClass lifetime)
    {
        return $"{Named(lifetime)}-bound";
    }

    private static string Named(LifetimeClass lifetime)
    {
        return lifetime switch
        {
            LifetimeClass.Temporary => "temporary",
            LifetimeClass.Activation => "activation",
            LifetimeClass.Dynamic => "dynamic",
            LifetimeClass.Constant => "constant",
            _ => throw new FormCompositionException($"No extent of this form has {lifetime}.")
        };
    }

    // Swaps the dynamic and constant classes to put the dynamic extent last. It is the widest and the stride then only
    // has to pass the other three.
    private static long SlotOf(long ordinal)
    {
        return ordinal ^ (ordinal >> 1);
    }

    private static MeaningValue SlotOf(IEngineTarget target, MeaningValue ordinal)
    {
        return target.Compute(
            MeaningEffect.Xor, Word,
            [ordinal, target.Compute(MeaningEffect.ShiftRight, Word, [ordinal, target.Constant(Word, 1)])]);
    }

    private static void WriteAddress(IEngineTarget target, ApiMethod addresses, FormParameters parameters)
    {
        var (lifetime, offset) = target.Begin(addresses);
        var origin = WordMasks.Sum(
            target,
            target.Constant(Word, parameters.Number(FirstOrigin)),
            target.Compute(
                MeaningEffect.Multiply, Word,
                [SlotOf(target, lifetime), target.Constant(Word, parameters.Number(Stride))]));

        target.Return(WordMasks.Sum(target, origin, offset));
        target.End();
    }

    private void WriteGrantedAt(IEngineTarget target, ApiMethod granted, FormParameters parameters)
    {
        var request = new ExtentRequest(target.Begin(granted));
        var reuse = Reuse(target, request);
        var took = WordMasks.Both(
            target,
            WordMasks.Not(target, WordMasks.Either(target, WordMasks.AnyBitSet(target, request.Release), reuse)),
            Fits(target, request.Used, request.Size, parameters));

        var bumped = WordMasks.Both(
            target,
            WordMasks.Sum(
                target,
                target.Constant(Word, Granting(parameters)),
                request.Used),
            took);

        target.Return(WordMasks.Either(target, WordMasks.Both(target, request.FreedAt, reuse), bumped));
        target.End();
    }

    private void WriteTakenAfter(IEngineTarget target, ApiMethod after, FormParameters parameters)
    {
        var request = new ExtentRequest(target.Begin(after));
        var took = InUseMask(target, request, parameters);

        target.Return(WordMasks.Sum(target, request.Used, WordMasks.Both(target, request.Size, took)));
        target.End();
    }

    private static void WriteRememberedAfter(IEngineTarget target, ApiMethod remembers)
    {
        var request = new ExtentRequest(target.Begin(remembers));
        target.Return(Remembered(target, request, request.Release, request.FreedAt));
        target.End();
    }

    private static void WriteRememberedSizeAfter(IEngineTarget target, ApiMethod sizes)
    {
        var request = new ExtentRequest(target.Begin(sizes));
        target.Return(Remembered(target, request, request.Size, request.FreedSize));
        target.End();
    }

    private static void WriteGrant(
        IEngineTarget target,
        ApiMethod grants,
        IReadOnlyList<ApiMethod> pure,
        IReadOnlyList<ApiState> held)
    {
        var (size, release) = target.Begin(grants);
        List<MeaningValue> read = [];
        foreach (var state in held) read.Add(target.Read(state));

        List<MeaningValue> stated = [size, release, read[0], read[1], read[2]];
        List<MeaningValue> results = [];
        foreach (var routine in pure)
            results.Add(
                target.Call(routine, [stated[2], stated[0], stated[1], stated[3], stated[4]])
                ?? throw new EmissionException($"{routine} returns an integer and returned none."));

        for (var at = 0; at < held.Count; at++) target.Write(held[at], results[at + 1]);

        target.Return(results[0]);
        target.End();
    }

    private void WriteExchangedReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var highest = AddressOf(LifetimeClass.Dynamic, Bound(LifetimeClass.Dynamic, parameters) - 1, parameters);
        if (highest > LowHalf || Granted(parameters) > LowHalf)
            throw new EmissionException(
                $"The Extent and lifetime form '{Name}' places the dynamic extent up to {highest}. The run it records "
                + "does not fit one value because half a value cannot hold that.");

        var taken = target.DeclareExchanged(Taken, 1);
        var remembered = target.DeclareExchanged(RememberedRun, 1);

        var addresses = target.DeclareRoutine(AddressOfRoutine, Word, [Word, Word]);
        var granted = target.DeclareRoutine(GrantedAtRoutine, Word, [Word, Word, Word, Word, Word]);
        var after = target.DeclareRoutine(TakenAfterRoutine, Word, [Word, Word, Word, Word, Word]);
        var remembers = target.DeclareRoutine(RememberedAfterRoutine, Word, [Word, Word, Word, Word, Word]);
        var sizes = target.DeclareRoutine(RememberedSizeAfterRoutine, Word, [Word, Word, Word, Word, Word]);
        var grants = target.DeclareRoutine(GrantRoutine, Word, [Word, Word]);

        WriteAddress(target, addresses, parameters);
        WriteGrantedAt(target, granted, parameters);
        WriteTakenAfter(target, after, parameters);
        WriteRememberedAfter(target, remembers);
        WriteRememberedSizeAfter(target, sizes);
        WriteExchangedGrant(target, grants, [granted, after, remembers, sizes], taken, remembered);

        build.Publish(
            Requirement.ExtentAndLifetime,
            EngineApi.Empty.Exposing(AddressableSpace, addresses).Exposing(ExtentGrant, grants));
    }

    private static void WriteExchangedGrant(
        IEngineTarget target,
        ApiMethod grants,
        IReadOnlyList<ApiMethod> pure,
        ApiState taken,
        ApiState remembered)
    {
        var (size, release) = target.Begin(grants);
        var again = target.Label();
        var moves = target.Label();
        var first = target.Constant(Word, 0);
        var low = target.Constant(Word, LowHalf);
        var half = target.Constant(Word, Half);

        target.Mark(again);
        var takenWas = target.Read(taken, first);
        var kept = target.Read(remembered, first);
        var keptAt = WordMasks.Both(target, kept, low);
        var keptSize = target.Compute(MeaningEffect.ShiftRight, Word, [kept, half]);

        List<MeaningValue> results = [];
        foreach (var routine in pure)
            results.Add(
                target.Call(routine, [takenWas, size, release, keptAt, keptSize])
                ?? throw new EmissionException($"{routine} returns an integer and returned none."));

        var keeps = WordMasks.Either(
            target,
            WordMasks.Both(target, results[2], low),
            target.Compute(MeaningEffect.ShiftLeft, Word, [results[3], half]));

        target.GoToWhen(target.Compare(MeaningRelation.Equal, keeps, kept), true, moves);
        var keptWas = target.Exchange(remembered, first, kept, keeps);
        target.GoToWhen(target.Compare(MeaningRelation.NotEqual, keptWas, kept), true, again);
        target.Return(results[0]);

        target.Mark(moves);
        var takenThen = target.Exchange(taken, first, takenWas, results[1]);
        target.GoToWhen(target.Compare(MeaningRelation.NotEqual, takenThen, takenWas), true, again);
        target.Return(results[0]);
        target.End();
    }

    private static MeaningValue Reuse(IEngineTarget target, ExtentRequest request)
    {
        var same = WordMasks.Not(
            target,
            WordMasks.AnyBitSet(target, target.Compute(MeaningEffect.Xor, Word, [request.FreedSize, request.Size])));

        var taking = WordMasks.Not(target, WordMasks.AnyBitSet(target, request.Release));
        var remembered = WordMasks.AnyBitSet(target, request.FreedAt);

        return WordMasks.Both(target, WordMasks.Both(target, taking, remembered), same);
    }

    private MeaningValue InUseMask(
        IEngineTarget target, ExtentRequest request, FormParameters parameters)
    {
        var giving = WordMasks.AnyBitSet(target, request.Release);

        return WordMasks.Both(
            target,
            WordMasks.Not(target, WordMasks.Either(target, giving, Reuse(target, request))),
            Fits(target, request.Used, request.Size, parameters));
    }

    private static MeaningValue Remembered(
        IEngineTarget target,
        ExtentRequest request,
        MeaningValue whenReleased,
        MeaningValue whenKept)
    {
        var giving = WordMasks.AnyBitSet(target, request.Release);
        var kept = WordMasks.Both(
            target,
            WordMasks.Both(target, whenKept, WordMasks.Not(target, giving)),
            WordMasks.Not(target, Reuse(target, request)));

        return WordMasks.Either(target, WordMasks.Both(target, whenReleased, giving), kept);
    }

    private long Granting(FormParameters parameters)
    {
        return AddressOf(LifetimeClass.Dynamic, parameters.Number(PositionsOutside), parameters);
    }

    private MeaningValue Fits(
        IEngineTarget target, MeaningValue taken, MeaningValue locations, FormParameters parameters)
    {
        var bound = target.Constant(Word, Granted(parameters));
        var room = WordMasks.AtMost(target, WordMasks.Sum(target, taken, locations), bound);
        var requested = WordMasks.AnyBitSet(target, locations);

        return WordMasks.Both(
            target, WordMasks.Both(target, room, requested), WordMasks.AtMost(target, locations, bound));
    }
}
