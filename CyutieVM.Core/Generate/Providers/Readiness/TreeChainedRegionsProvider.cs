using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>Stages a part under a key derived from its parent's key in a tree of parts.</summary>
internal sealed partial class TreeChainedRegionsProvider : IReadinessForm
{
    public const string Name = "tree-chained-regions";

    private const string Regions = "regions";
    private const string ParentKey = "the-parents-key";
    private const string TreeBreadthFirst = "the-tree-breadth-first";

    private const string ChainStep = "chain-step";

    private const string SiblingStep = "sibling-step";

    private const string ChainRotation = "chain-turn";

    private const string AnchorRotation = "anchor-turn";

    private const string Anchored = "readinessTreeAnchored";

    private const string KeyRun = "readinessTreeKeys";

    private const string BoundRun = "readinessTreeBound";

    private const string OpensRoutine = "readinessTreeOpens";
    private const string AnchorsRoutine = "readinessTreeAnchors";
    private const string StepsRoutine = "readinessTreeSteps";

    private const ulong Domain = 0x54_52_45_45_43_48_41_4EUL;

    private const int PartSpan = 13;

    private const int OrdinalSpan = 251;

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
            .WithChoice(Stagings.PartCondition, ParentKey)
            .WithChoice(Stagings.Order, TreeBreadthFirst)
            .WithNumber(
                Stagings.StagedParts,
                Stagings.RunAbove(
                    needs.Guarded, Stagings.LeastParts, (long)(words.Next() % PartSpan), Name, "parts"))
            .WithNumber(Stagings.DerivationDomain, unchecked((long)words.Next()))
            .WithNumber(Stagings.DerivationOrdinal, 1 + (long)(words.Next() % OrdinalSpan))
            .WithNumber(ChainStep, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(SiblingStep, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(ChainRotation, 1 + (long)(words.Next() % (Stagings.Places - 1)))
            .WithNumber(AnchorRotation, 1 + (long)(words.Next() % (Stagings.Places - 1)));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public int Staged(FormParameters parameters)
    {
        return (int)parameters.Number(Stagings.StagedParts);
    }

    /// <summary>Returns the tree breadth first to stage every parent before its children.</summary>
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
        var taken = new ulong?[Staged(parameters)];
        List<ulong> keys = [];
        foreach (var part in route)
        {
            var at = Position(part, parameters);
            if (taken[at] is not null)
                throw new EmissionException(
                    $"The Readiness form '{Name}' is given a route that stages part {at} twice.");

            ulong key;
            if (bound[at] != unchecked((ulong)Stagings.NoKey)) key = bound[at];
            else if (at == 0) key = Anchoring(anchor, parameters);
            else
                key = taken[Parent(at)] is { } above
                    ? Stepping(above, at, parameters)
                    : throw new EmissionException(
                        $"The Readiness form '{Name}' steps part {at} from part {Parent(at)} that the route has not "
                        + "staged. The reader rejects it.");

            taken[at] = key;
            keys.Add(key);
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

    private static int Parent(int part)
    {
        return (part - 1) >> 1;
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
        var keys = new ulong[parts];
        keys[0] = Anchoring(anchor, parameters);
        for (var part = 1; part < parts; part++) keys[part] = Stepping(keys[Parent(part)], part, parameters);

        return keys;
    }

    private static ulong Anchoring(ulong anchor, FormParameters parameters)
    {
        return Stagings.RotateLeft(anchor, parameters.Number(AnchorRotation)) | 1UL;
    }

    private static ulong Stepping(ulong key, int part, FormParameters parameters)
    {
        var carried = unchecked(
            (key * (ulong)parameters.Number(ChainStep)) + ((ulong)part * (ulong)parameters.Number(SiblingStep)));

        return Stagings.RotateLeft(carried, parameters.Number(ChainRotation)) | 1UL;
    }

    private static int Position(int part, FormParameters parameters)
    {
        if (part >= 0 && part < parameters.Number(Stagings.StagedParts)) return part;

        throw new EmissionException(
            $"The Readiness form '{Name}' stages {parameters.Number(Stagings.StagedParts)} parts but {part} is not one "
            + "of them.");
    }
}
