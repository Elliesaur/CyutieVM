using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>Stages each part under a separately derived value. No part's key can be reached from another.</summary>
internal sealed partial class RegionKeysProvider : IReadinessForm
{
    public const string Name = "per-region-independent-keys";

    private const string Regions = "regions";
    private const string SeparateDerivedWord = "a-word-derived-apart-for-each";
    private const string Walk = "the-walk";

    private const string WalkOrigin = "walk-origin";

    private const string WalkReversed = "walk-reversed";

    private const string KeyFold = "fold-of-a-part";

    private const string KeyRotation = "turn-of-a-part";

    private const string MarkWord = "mark-word";

    private const string KeyRun = "readinessKeys";

    private const string MarkRun = "readinessMarks";

    private const string PlacesRoutine = "readinessPlaces";
    private const string KeyedRoutine = "readinessKeyed";
    private const string MarkedRoutine = "readinessMarked";

    private const ulong Domain = 0x41_50_41_52_54_52_47_4EUL;

    private const int LeastPartBits = 3;

    private const int PartBitSpan = 3;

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
        var parts = Stagings.PowerAbove(
            needs.Guarded, LeastPartBits, (int)(words.Next() % PartBitSpan), Name, "parts");

        var parameters = FormParameters.None
            .WithChoice(Stagings.StagedContent, Regions)
            .WithChoice(Stagings.PartCondition, SeparateDerivedWord)
            .WithChoice(Stagings.Order, Walk)
            .WithNumber(Stagings.StagedParts, parts)
            .WithNumber(Stagings.DerivationDomain, unchecked((long)words.Next()))
            .WithNumber(Stagings.DerivationOrdinal, 1 + (long)(words.Next() % OrdinalSpan))
            .WithNumber(WalkOrigin, 1 + (long)(words.Next() % (ulong)(parts - 1)))
            .WithNumber(WalkReversed, (long)(words.Next() & 1UL))
            .WithNumber(KeyFold, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(KeyRotation, 1 + (long)(words.Next() % (Stagings.Places - 1)))
            .WithNumber(MarkWord, unchecked((long)(words.Next() | 1UL)));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public int Staged(FormParameters parameters)
    {
        return (int)parameters.Number(Stagings.StagedParts);
    }

    /// <summary>Returns every part in the order in which the values of the schedule are derived.</summary>
    public IReadOnlyList<int> Order(FormParameters parameters)
    {
        var parts = Staged(parameters);
        var walk = new int[parts];
        for (var part = 0; part < parts; part++) walk[Placed(part, parameters)] = part;

        return walk;
    }

    public ulong KeyOf(int part, SeedWords words, FormParameters parameters)
    {
        var derived = words.Of(
            unchecked((ulong)parameters.Number(Stagings.DerivationDomain)),
            (int)parameters.Number(Stagings.DerivationOrdinal) + Placed(part, parameters));

        return Keyed(derived, part, parameters);
    }

    /// <summary>Returns the key of each part of a route. No part's key depends on another's.</summary>
    public IReadOnlyList<ulong> KeysAlong(
        IReadOnlyList<int> route, IReadOnlyList<ulong> bound, SeedWords words, FormParameters parameters)
    {
        Stagings.AssertBound(bound, Staged(parameters), Name);

        HashSet<int> staged = [];
        List<ulong> keys = [];
        foreach (var part in route)
        {
            if (part < 0 || part >= Staged(parameters) || !staged.Add(part))
                throw new EmissionException(
                    $"The Readiness form '{Name}' stages {Staged(parameters)} parts. A route naming part {part} names "
                    + "one that it does not have or has already staged.");

            keys.Add(
                bound[part] != unchecked((ulong)Stagings.NoKey) ? bound[part] : KeyOf(part, words, parameters));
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

    private static int Placed(int part, FormParameters parameters)
    {
        return Stagings.WalkedTo(
            part,
            (int)parameters.Number(Stagings.StagedParts),
            parameters.Number(WalkOrigin),
            parameters.Number(WalkReversed) != 0);
    }

    private static ulong Keyed(ulong derived, int part, FormParameters parameters)
    {
        var folded = derived
                     ^ unchecked((ulong)(part + 1) * (ulong)parameters.Number(KeyFold));

        return Stagings.RotateLeft(folded, parameters.Number(KeyRotation)) | 1UL;
    }
}
