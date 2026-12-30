using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>Places the four lifetime classes as ordered bands of one space.</summary>
internal sealed class FourBandsProvider : IExtentAndLifetimeForm
{
    public const string Name = "four-bands";

    private const string AddressableSpace = "addressable-space";

    private const string ExtentGrant = "grants-an-extent";

    private const string AddressRoutine = "addressOf";
    private const string GrantRoutine = "grant";
    private const string GrantedAtRoutine = "grantAt";
    private const string InUseAfterRoutine = "takenAfter";

    private const string InUse = "dynamicTaken";

    private const string Layout = "layout";
    private const string ExtentName = "extent";
    private const string BandOrder = "band-order";
    private const string SpaceOrigin = "space-origin";
    private const string OriginBits = "origin-bits";
    private const string OriginShift = "origin-scale";
    private const string PackedOrigins = "packed-origins";
    private const string RunHeader = "run-header-locations";
    private const string RunCountAt = "run-count-at";
    private const string ReservedAbove = "activation-reserved-above";

    private const string PositionsOutside = "dynamic-held-outside";

    private const string Space = "space";

    private const string Ordered = "ordered-bands";

    private const int OriginWidth = 16;

    private const int OriginScale = 8;

    private const long HeaderLocations = 1;

    private const long CountAt = 0;

    private const ulong Domain = 0x46_4F_55_52_42_41_4E_44UL;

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
        foreach (var lifetime in Classes)
            bounds[lifetime] = Extents.Holding(lifetime, words, chosenSoFar.Set);

        var scale = ScaleFor(bounds);
        var order = Shuffled(words, bounds, scale);

        var parameters = FormParameters.None
            .WithChoice(Layout, Ordered)
            .WithChoice(ExtentName, Space)
            .WithChoice(BandOrder, string.Join(",", order.Select(Named)))
            .WithNumber(SpaceOrigin, 1 + (long)(words.Next() % 255))
            .WithNumber(OriginBits, OriginWidth)
            .WithNumber(OriginShift, scale)
            .WithNumber(PackedOrigins, Packed(order, bounds, scale))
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
                $"The Extent and lifetime form '{Name}' grants runs of the dynamic band alone. It has no run of the "
                + $"{Named(lifetime)} class outside a grant.");

        var held = parameters.Number(PositionsOutside);
        var from = ClaimedRun.Above(claimed, lifetime, claimed.Set.Needed.MemoryPositions);
        var reserved = ClaimedNeeds.After(asking, lifetime, claimed.Set);

        return from + reserved < held
            ? (from, held - reserved - from)
            : throw new FormCompositionException(
                $"The Extent and lifetime form '{Name}' has {held} positions in the dynamic band outside its grant. "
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

        return parameters.Number(SpaceOrigin) + Origin(lifetime, parameters) + position;
    }

    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var taken = target.Isolates ? target.DeclareExchanged(InUse, 1) : target.DeclareState(InUse, Word);
        var addresses = target.DeclareRoutine(AddressRoutine, Word, [Word, Word]);
        var granted = target.DeclareRoutine(GrantedAtRoutine, Word, [Word, Word, Word]);
        var after = target.DeclareRoutine(InUseAfterRoutine, Word, [Word, Word, Word]);
        var grants = target.DeclareRoutine(GrantRoutine, Word, [Word, Word]);

        WriteAddress(target, addresses, parameters);
        WriteGrantStart(target, granted, parameters);
        WriteInUseAfter(target, after, parameters);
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

    private static LifetimeClass[] Shuffled(
        WordStream words, IReadOnlyDictionary<LifetimeClass, long> bounds, int scale)
    {
        var total = 0L;
        foreach (var lifetime in Classes) total += Rounded(bounds[lifetime], scale);

        var stated = (long)(1L << OriginWidth) << scale;
        List<LifetimeClass> absorbing =
            [.. Classes.Where(one => total - Rounded(bounds[one], scale) < stated)];

        if (absorbing.Count == 0)
            throw new FormCompositionException(
                $"The four bands of this build have {total} locations together. No origin of {OriginWidth} bits at a "
                + $"scale of {scale} can express a band placed past {stated - 1} and no order of the bands places all "
                + "of them within reach.");

        var last = absorbing[(int)(words.Next() % (ulong)absorbing.Count)];
        var above = Classes.Where(one => one != last).ToArray();
        for (var at = above.Length - 1; at > 0; at--)
        {
            var with = (int)(words.Next() % (ulong)(at + 1));
            (above[at], above[with]) = (above[with], above[at]);
        }

        return [.. above, last];
    }

    private static long Packed(
        IReadOnlyList<LifetimeClass> order, IReadOnlyDictionary<LifetimeClass, long> bounds, int scale)
    {
        var cursor = 0L;
        var packed = 0UL;
        foreach (var lifetime in order)
        {
            var laid = cursor >> scale;
            if (laid >= 1L << OriginWidth)
                throw new FormCompositionException(
                    $"This choice places the {Named(lifetime)} band at {cursor} and no origin of {OriginWidth} bits at "
                    + $"a scale of {scale} can express that.");

            packed |= (ulong)laid << ((int)lifetime * OriginWidth);
            cursor += Rounded(bounds[lifetime], scale);
        }

        return unchecked((long)packed);
    }

    private static int ScaleFor(IReadOnlyDictionary<LifetimeClass, long> bounds)
    {
        for (var scale = OriginScale;; scale++)
        {
            var total = Classes.Sum(one => Rounded(bounds[one], scale));
            var stated = (long)(1L << OriginWidth) << scale;
            if (Classes.Any(one => total - Rounded(bounds[one], scale) < stated)) return scale;
        }
    }

    private static long Rounded(long bound, int scale)
    {
        var boundary = 1L << scale;

        return (bound + boundary - 1) / boundary * boundary;
    }

    private static long Mask(int bits)
    {
        return (1L << bits) - 1;
    }

    private long Granting(FormParameters parameters)
    {
        return AddressOf(LifetimeClass.Dynamic, parameters.Number(PositionsOutside), parameters);
    }

    private static long Origin(LifetimeClass lifetime, FormParameters parameters)
    {
        var bits = (int)parameters.Number(OriginBits);
        var packed = unchecked((ulong)parameters.Number(PackedOrigins));

        return (long)((packed >> ((int)lifetime * bits)) & (ulong)Mask(bits))
               << (int)parameters.Number(OriginShift);
    }

    private static void WriteAddress(IEngineTarget target, ApiMethod addresses, FormParameters parameters)
    {
        var (lifetime, offset) = target.Begin(addresses);
        var shifted = target.Compute(
            MeaningEffect.ShiftRight, Word,
            [
                target.Constant(Word, parameters.Number(PackedOrigins)),
                target.Compute(
                    MeaningEffect.Multiply, Word,
                    [lifetime, target.Constant(Word, parameters.Number(OriginBits))])
            ]);

        var origin = target.Compute(
            MeaningEffect.ShiftLeft, Word,
            [
                target.Compute(
                    MeaningEffect.And, Word,
                    [shifted, target.Constant(Word, Mask((int)parameters.Number(OriginBits)))]),
                target.Constant(Word, parameters.Number(OriginShift))
            ]);

        var based = target.Compute(
            MeaningEffect.Add, Word, [target.Constant(Word, parameters.Number(SpaceOrigin)), origin]);

        target.Return(target.Compute(MeaningEffect.Add, Word, [based, offset]));
        target.End();
    }

    private void WriteGrantStart(IEngineTarget target, ApiMethod granted, FormParameters parameters)
    {
        var (used, size, release) = target.Begin(granted);
        var taking = WordMasks.Not(target, WordMasks.AnyBitSet(target, release));
        var fits = Fits(target, used, size, parameters);
        var where = WordMasks.Sum(
            target,
            target.Constant(Word, Granting(parameters)),
            used);

        target.Return(WordMasks.Both(target, WordMasks.Both(target, where, taking), fits));
        target.End();
    }

    private void WriteInUseAfter(IEngineTarget target, ApiMethod after, FormParameters parameters)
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
