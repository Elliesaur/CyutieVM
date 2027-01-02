using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>
/// Places the four lifetime classes as bands of one space. A polynomial over the class computes each origin.
/// </summary>
internal abstract class BandsByDifferencesProvider : IExtentAndLifetimeForm
{
    private const string AddressableSpace = "addressable-space";

    private const string ExtentGrant = "grants-an-extent";

    private const string AddressRoutine = "addressOfByDifferences";
    private const string GrantRoutine = "grantDownward";
    private const string GrantedAtRoutine = "grantBelow";
    private const string InUseAfterRoutine = "takenBelowAfter";

    private const string Taken = "dynamicTakenBelow";

    private const string Layout = "layout";
    private const string ExtentName = "extent";
    private const string BandOrder = "band-order";
    private const string SpaceOrigin = "space-origin";

    private const string FirstOrigin = "first-origin";

    private const string FirstDifference = "first-difference";
    private const string SecondDifference = "second-difference";
    private const string ThirdDifference = "third-difference";

    private const string PositionsOutside = "dynamic-held-outside";

    private const string Space = "space";

    private const string Interpolated = "bands-at-interpolated-origins";

    private const int LeastGap = 1;

    private const int GapSpan = 255;

    private static readonly LifetimeClass[] Classes = Enum.GetValues<LifetimeClass>();

    private static readonly MeaningType Word = WordMasks.Word;

    public Requirement Requirement => Requirement.ExtentAndLifetime;

    public abstract string Form { get; }

    public virtual CellPlaces Places => CellPlaces.Fixed;

    public bool GrantsDownward => true;

    public IReadOnlyCollection<string> Capabilities { get; } = [AddressableSpace, ExtentGrant];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } = [];

    protected abstract ulong Domain { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        Dictionary<LifetimeClass, long> bounds = [];
        foreach (var lifetime in Classes)
            bounds[lifetime] = Extents.Holding(lifetime, words, chosenSoFar.Set);

        var order = Classes.ToArray();
        for (var at = order.Length - 1; at > 0; at--)
        {
            var with = (int)(words.Next() % (ulong)(at + 1));
            (order[at], order[with]) = (order[with], order[at]);
        }

        Dictionary<LifetimeClass, long> origins = [];
        var cursor = 0L;
        foreach (var lifetime in order)
        {
            cursor += LeastGap + (long)(words.Next() % GapSpan);
            origins[lifetime] = cursor;
            cursor += bounds[lifetime];
        }

        var (first, differences) = Differenced(origins);
        var parameters = FormParameters.None
            .WithChoice(Layout, Interpolated)
            .WithChoice(ExtentName, Space)
            .WithChoice(BandOrder, string.Join(",", order.Select(Named)))
            .WithNumber(SpaceOrigin, 1 + (long)(words.Next() % 255))
            .WithNumber(FirstOrigin, first)
            .WithNumber(FirstDifference, differences[0])
            .WithNumber(SecondDifference, differences[1])
            .WithNumber(ThirdDifference, differences[2])
            .WithNumber(
                PositionsOutside, Extents.PositionsOutside(bounds[LifetimeClass.Dynamic], chosenSoFar.Set));

        foreach (var lifetime in Classes) parameters = parameters.WithNumber(Bounded(lifetime), bounds[lifetime]);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        parameters = StateHomes.AddHome(parameters, words, chosenSoFar);

        return new FormChoice(Requirement, Form, parameters);
    }

    public string Extent(LifetimeClass lifetime, FormParameters parameters)
    {
        return parameters.Choice(ExtentName);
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
                $"The Extent and lifetime form '{Form}' grants runs of the dynamic band alone. It has no run of the "
                + $"{Named(lifetime)} class outside a grant.");

        var held = parameters.Number(PositionsOutside);
        var from = ClaimedRun.Above(claimed, lifetime, claimed.Set.Needed.MemoryPositions);
        var reserved = ClaimedNeeds.After(asking, lifetime, claimed.Set);

        return from + reserved < held
            ? (from, held - reserved - from)
            : throw new FormCompositionException(
                $"The Extent and lifetime form '{Form}' has {held} positions in the dynamic band outside its grant. "
                + $"The memory a level places there and the runs already claimed reach {from} and another {reserved} "
                + $"are reserved for the claimants chosen after {asking}.");
    }

    public long AddressOf(LifetimeClass lifetime, long position, FormParameters parameters)
    {
        var bound = Bound(lifetime, parameters);
        if (position < 0 || position >= bound)
            throw new ArgumentOutOfRangeException(
                nameof(position), position,
                $"The {Named(lifetime)} band has {bound} locations and none at this position.");

        return parameters.Number(SpaceOrigin) + Origin((long)lifetime, parameters) + position;
    }

    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var taken = target.Isolates ? target.DeclareExchanged(Taken, 1) : target.DeclareState(Taken, Word);
        var addresses = target.DeclareRoutine(AddressRoutine, Word, [Word, Word]);
        var granted = target.DeclareRoutine(GrantedAtRoutine, Word, [Word, Word, Word]);
        var after = target.DeclareRoutine(InUseAfterRoutine, Word, [Word, Word, Word]);
        var grants = target.DeclareRoutine(GrantRoutine, Word, [Word, Word]);

        WriteAddress(target, addresses, parameters);
        WriteGrantStart(target, granted, parameters);
        WriteTakenAfter(target, after, parameters);
        if (target.Isolates) WriteExchangedGrant(target, grants, granted, after, taken);
        else WriteGrant(target, grants, granted, after, taken);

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
            _ => throw new FormCompositionException($"No band of this form has {lifetime}.")
        };
    }

    private (long First, long[] Differences) Differenced(IReadOnlyDictionary<LifetimeClass, long> origins)
    {
        if (Classes.Length != 4)
            throw new FormCompositionException(
                $"The Extent and lifetime form '{Form}' derives an origin through three differences and places four "
                + $"classes but this build declares {Classes.Length}.");

        long[] at = [.. Classes.OrderBy(one => (int)one).Select(one => origins[one])];
        var first = unchecked(at[1] - at[0]);
        var second = unchecked(at[2] - (2 * at[1]) + at[0]);
        var third = unchecked(at[3] - (3 * at[2]) + (3 * at[1]) - at[0]);

        return (at[0], [first, second, third]);
    }

    private static long Origin(long ordinal, FormParameters parameters)
    {
        return unchecked(
            parameters.Number(FirstOrigin)
            + (parameters.Number(FirstDifference) * ordinal)
            + (parameters.Number(SecondDifference) * Pairs(ordinal))
            + (parameters.Number(ThirdDifference) * Triples(ordinal)));
    }

    private static long Pairs(long ordinal)
    {
        return ordinal * (ordinal - 1) >> 1;
    }

    private static long Triples(long ordinal)
    {
        return ordinal & (ordinal >> 1) & 1;
    }

    private long Top(FormParameters parameters)
    {
        var bound = Bound(LifetimeClass.Dynamic, parameters);

        return AddressOf(LifetimeClass.Dynamic, bound - 1, parameters) + 1;
    }

    private static void WriteAddress(IEngineTarget target, ApiMethod addresses, FormParameters parameters)
    {
        var (lifetime, offset) = target.Begin(addresses);
        var pairs = target.Compute(
            MeaningEffect.ShiftRight, Word,
            [
                target.Compute(
                    MeaningEffect.Multiply, Word,
                    [lifetime, target.Compute(MeaningEffect.Subtract, Word, [lifetime, target.Constant(Word, 1)])]),
                target.Constant(Word, 1)
            ]);

        var triples = WordMasks.Both(
            target,
            WordMasks.Both(
                target, lifetime, target.Compute(MeaningEffect.ShiftRight, Word, [lifetime, target.Constant(Word, 1)])),
            target.Constant(Word, 1));

        var carried = WordMasks.Sum(
            target,
            WordMasks.Sum(
                target,
                Scaled(target, lifetime, parameters.Number(FirstDifference)),
                Scaled(target, pairs, parameters.Number(SecondDifference))),
            Scaled(target, triples, parameters.Number(ThirdDifference)));

        var based = target.Constant(
            Word, unchecked(parameters.Number(SpaceOrigin) + parameters.Number(FirstOrigin)));

        target.Return(WordMasks.Sum(target, WordMasks.Sum(target, based, carried), offset));
        target.End();
    }

    private static MeaningValue Scaled(IEngineTarget target, MeaningValue value, long difference)
    {
        return target.Compute(MeaningEffect.Multiply, Word, [value, target.Constant(Word, difference)]);
    }

    private void WriteGrantStart(IEngineTarget target, ApiMethod granted, FormParameters parameters)
    {
        var (used, size, release) = target.Begin(granted);
        var taking = WordMasks.Not(target, WordMasks.AnyBitSet(target, release));
        var fits = Fits(target, used, size, parameters);
        var below = target.Compute(
            MeaningEffect.Subtract,
            Word,
            [
                target.Constant(Word, Top(parameters)),
                WordMasks.Sum(target, used, size)
            ]);

        target.Return(WordMasks.Both(target, WordMasks.Both(target, below, taking), fits));
        target.End();
    }

    private void WriteTakenAfter(IEngineTarget target, ApiMethod after, FormParameters parameters)
    {
        var received = target.Begin(after);
        var taken = received[0];
        var locations = received[1];

        var giving = WordMasks.AnyBitSet(target, received[2]);
        var took = WordMasks.Both(target, WordMasks.Not(target, giving), Fits(target, taken, locations, parameters));
        var back = target.Compute(MeaningEffect.Subtract, Word, [taken, locations]);
        var gave = WordMasks.Both(target, giving, WordMasks.AtMost(target, locations, taken));
        var moved = WordMasks.Either(
            target,
            WordMasks.Both(target, WordMasks.Sum(target, taken, locations), took),
            WordMasks.Both(target, back, gave));

        var neither = WordMasks.Not(target, WordMasks.Either(target, took, gave));

        target.Return(WordMasks.Either(target, moved, WordMasks.Both(target, taken, neither)));
        target.End();
    }

    private static void WriteGrant(
        IEngineTarget target, ApiMethod grants, ApiMethod granted, ApiMethod after, ApiState held)
    {
        var (size, release) = target.Begin(grants);
        var taken = target.Read(held);
        var where = target.Call(granted, [taken, size, release])
            ?? throw new EmissionException("Where a grant begins is an integer and this routine returned none.");

        var moved = target.Call(after, [taken, size, release])
            ?? throw new EmissionException("What is taken after is an integer and this routine returned none.");

        target.Write(held, moved);
        target.Return(where);
        target.End();
    }

    private static void WriteExchangedGrant(
        IEngineTarget target, ApiMethod grants, ApiMethod granted, ApiMethod after, ApiState held)
    {
        var (size, release) = target.Begin(grants);
        var again = target.Label();
        var first = target.Constant(Word, 0);

        target.Mark(again);
        var taken = target.Read(held, first);
        var where = target.Call(granted, [taken, size, release])
            ?? throw new EmissionException("Where a grant begins is an integer and this routine returned none.");

        var moved = target.Call(after, [taken, size, release])
            ?? throw new EmissionException("What is taken after is an integer and this routine returned none.");

        var was = target.Exchange(held, first, taken, moved);
        target.GoToWhen(target.Compare(MeaningRelation.NotEqual, was, taken), true, again);
        target.Return(where);
        target.End();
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
