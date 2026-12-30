using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>
/// Stages a part under the key of the route that reached it. The order in which parts run is the condition.
/// </summary>
internal sealed partial class BlockChainedRegionsProvider : IReadinessForm
{
    public const string Name = "block-chained-regions";

    private const string Regions = "regions";
    private const string RouteWithKey = "the-route-with-the-key-in-hand";
    private const string Route = "the-route";

    private const string ResetsEvery = "resets-every";

    private const string ChainStep = "chain-step";

    private const string ChainRotation = "chain-turn";

    private const string AnchorRotation = "anchor-turn";

    private const string Anchored = "readinessAnchored";

    private const string Chained = "readinessChained";

    private const string ResetRun = "readinessResets";

    private const string StagedRun = "readinessStaged";

    private const string OpensRoutine = "readinessOpens";
    private const string AnchorsRoutine = "readinessAnchors";
    private const string AdvanceRoutine = "readinessAdvance";

    private const ulong Domain = 0x43_48_41_49_4E_52_47_4EUL;

    private const int PartSpan = 13;

    private const int OrdinalSpan = 251;

    private const int LeastResetBits = 1;

    private const int ResetBitSpan = 3;

    private static readonly MeaningType Word = Stagings.Word;

    public Requirement Requirement => Requirement.Readiness;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } = [Stagings.StagesRegions];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Seed, Stagings.DerivesWords),
        new FormNeed(Requirement.Program, Stagings.RecoversOperations)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var needs = chosenSoFar.Set.Needed;

        var parameters = FormParameters.None
            .WithChoice(Stagings.StagedContent, Regions)
            .WithChoice(Stagings.PartCondition, RouteWithKey)
            .WithChoice(Stagings.Order, Route)
            .WithNumber(
                Stagings.StagedParts,
                Stagings.RunAbove(
                    needs.Guarded, Stagings.LeastParts, (long)(words.Next() % PartSpan), Name, "parts"))
            .WithNumber(Stagings.DerivationDomain, unchecked((long)words.Next()))
            .WithNumber(Stagings.DerivationOrdinal, 1 + (long)(words.Next() % OrdinalSpan))
            .WithNumber(ResetsEvery, 1L << (LeastResetBits + (int)(words.Next() % ResetBitSpan)))
            .WithNumber(ChainStep, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(ChainRotation, 1 + (long)(words.Next() % (Stagings.Places - 1)))
            .WithNumber(AnchorRotation, 1 + (long)(words.Next() % (Stagings.Places - 1)));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public int Staged(FormParameters parameters)
    {
        return (int)parameters.Number(Stagings.StagedParts);
    }

    public IReadOnlyList<int> Order(FormParameters parameters)
    {
        List<int> route = [];
        for (var part = 0; part < Staged(parameters); part++) route.Add(part);

        return route;
    }

    public ulong KeyOf(int part, SeedWords words, FormParameters parameters)
    {
        return Scheduled(Anchor(words, parameters), parameters)[Position(part, parameters)];
    }

    public IReadOnlyList<ulong> KeysAlong(
        IReadOnlyList<int> route, IReadOnlyList<ulong> bound, SeedWords words, FormParameters parameters)
    {
        Stagings.AssertBound(bound, Staged(parameters), Name);

        var anchor = Anchor(words, parameters);
        var staged = new bool[Staged(parameters)];
        var chained = unchecked((ulong)Stagings.NoKey);
        List<ulong> keys = [];
        foreach (var part in route)
        {
            var at = Position(part, parameters);
            if (staged[at])
                throw new EmissionException(
                    $"The Readiness form '{Name}' is given a route that stages part {at} twice.");

            var resets = Resets(at, parameters);
            if (!resets && !staged[at - 1])
                throw new EmissionException(
                    $"The Readiness form '{Name}' chains part {at} from part {at - 1} that the route has not staged. "
                    + "The engine rejects it.");

            chained = !resets
                ? Advancing(chained, parameters)
                : bound[at] != unchecked((ulong)Stagings.NoKey)
                    ? bound[at]
                    : Anchoring(anchor, at, parameters);

            staged[at] = true;
            keys.Add(chained);
        }

        return keys;
    }

    public IReadOnlyList<byte> Stage(IReadOnlyList<byte> usable, ulong key)
    {
        return Stagings.Masked(usable, key);
    }

    public IReadOnlyList<byte> Unstage(IReadOnlyList<byte> carried, ulong key)
    {
        return Stagings.Opened(carried, key);
    }

    public MeaningValue WriteReady(
        IReadOnlyList<ApiMethod> stages, MeaningOp ready, IEngineTarget target, FormParameters parameters)
    {
        return Stagings.WriteStaging(stages, ready, target, Name);
    }

    private static ulong Anchor(SeedWords words, FormParameters parameters)
    {
        return words.Of(
            unchecked((ulong)parameters.Number(Stagings.DerivationDomain)),
            (int)parameters.Number(Stagings.DerivationOrdinal));
    }

    private static ulong[] Scheduled(ulong anchor, FormParameters parameters)
    {
        var parts = (int)parameters.Number(Stagings.StagedParts);
        var every = parameters.Number(ResetsEvery);
        var keys = new ulong[parts];
        for (var part = 0; part < parts; part++)
            keys[part] = (part & (every - 1)) == 0
                ? Anchoring(anchor, part, parameters)
                : Advancing(keys[part - 1], parameters);

        return keys;
    }

    private static ulong Anchoring(ulong anchor, int part, FormParameters parameters)
    {
        return Stagings.RotateLeft(
            unchecked(anchor + ((ulong)part * (ulong)parameters.Number(ChainStep))),
            parameters.Number(AnchorRotation)) | 1UL;
    }

    private static ulong Advancing(ulong key, FormParameters parameters)
    {
        return Stagings.RotateLeft(
            unchecked(key * (ulong)parameters.Number(ChainStep)), parameters.Number(ChainRotation)) | 1UL;
    }

    private static int Position(int part, FormParameters parameters)
    {
        if (part >= 0 && part < parameters.Number(Stagings.StagedParts)) return part;

        throw new EmissionException(
            $"The Readiness form '{Name}' stages {parameters.Number(Stagings.StagedParts)} parts but {part} is not one "
            + "of them.");
    }

    private static bool Resets(int part, FormParameters parameters)
    {
        return (part & (parameters.Number(ResetsEvery) - 1)) == 0;
    }
}
