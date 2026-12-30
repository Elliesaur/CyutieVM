using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>Recovers the seed by folding several values of the stored digest over the material of this form.</summary>
internal sealed class FoldedRunsProvider : ISeedForm
{
    public const string Name = "folded-runs";

    private const string DigestCapability = "reaches-blake2s";

    private const string DerivesWords = "derives-words";

    private const string RecoverSeedRoutine = "foldSeed";
    private const string DeriveValueRoutine = "turnWord";

    private const string SeedState = "foldedSeed";

    private const string SeedStorage = "carries-the-seed";
    private const string Mix = "mixing";
    private const string Runs = "key-words";
    private const string Base = "run-base";
    private const string Fold = "fold-turn";
    private const string FirstRotation = "first-turn";
    private const string LastShift = "last-shift";

    private const long FewestRuns = 2;

    private const int DigestWords = 4;

    private const int StoredWords = 4;

    private const int WordBytes = 8;

    private const int Bits = 64;

    private const ulong Domain = 0x46_4F_4C_44_45_44_52_4EUL;

    private const ulong KeyDomain = 0x46_4F_4C_44_43_41_52_52UL;

    private static readonly MeaningType Word = new(64, false, false, false);

    private static readonly MeaningType Count = new(32, false, false, false);

    public Requirement Requirement => Requirement.Seed;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } = [DigestCapability, DerivesWords];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } = [];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var parameters = FormParameters.None
            .WithChoice(SeedStorage, "folded-runs")
            .WithChoice(Mix, "turned")
            .WithNumber(Runs, FewestRuns + (long)(words.Next() % 2))
            .WithNumber(Base, (long)(words.Next() % 61) * DigestWords)
            .WithNumber(Fold, 7 + (long)(words.Next() % 47))
            .WithNumber(FirstRotation, 13 + (long)(words.Next() % 19))
            .WithNumber(LastShift, 17 + (long)(words.Next() % 15));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var digest = AlgorithmPrimitives.Declare(target, AlgorithmPrimitives.KeyedDigest);
        var carried = StoredKeyBytes.Declare(target);
        var held = target.DeclareState(SeedState, Word);

        var recovers = target.DeclareRoutine(RecoverSeedRoutine, Word, []);
        target.Begin(recovers);
        var material = target.Call(carried, [])
            ?? throw new EmissionException("The material is a host run and this host call returned none.");

        var folded = target.Constant(Word, 0);
        foreach (var ordinal in RunOrdinals(parameters))
        {
            var word = target.Call(digest, [material, target.Constant(Word, ordinal)])
                       ?? throw new EmissionException("The stored digest is an integer and this host call returned none.");

            folded = target.Compute(
                MeaningEffect.Add, Word, [WriteRotateLeft(target, folded, (int)parameters.Number(Fold)), word]);
        }

        target.Write(held, folded);
        target.Return(folded);
        target.End();

        var derives = target.DeclareRoutine(DeriveValueRoutine, Word, [Word, Word]);
        var (domain, number) = target.Begin(derives);
        target.Return(Mixed(target, target.Read(held), domain, number, parameters));
        target.End();

        build.Publish(
            Requirement.Seed,
            EngineApi.Empty.Exposing(DigestCapability, recovers).Exposing(DerivesWords, derives));
    }

    public IReadOnlyList<byte> WriteKeyBytes(ulong seed, FormParameters parameters)
    {
        var ordinals = RunOrdinals(parameters);
        var written = new byte[WordBytes * (ordinals.Count + StoredWords)];
        for (var run = 0; run < ordinals.Count; run++)
        for (var by = 0; by < WordBytes; by++)
            written[WordBytes * run + by] = (byte)(unchecked((ulong)ordinals[run]) >> (by * 8));

        var words = new WordStream(seed, KeyDomain);
        for (var word = 0; word < StoredWords; word++)
        {
            var carried = words.Next();
            for (var by = 0; by < WordBytes; by++)
                written[WordBytes * (ordinals.Count + word) + by] = (byte)(carried >> (by * 8));
        }

        return SeedBytes.PrependWatermark(parameters, written);
    }

    public ulong Recovered(ulong seed, FormParameters parameters)
    {
        var material = WriteKeyBytes(seed, parameters);
        var turn = (int)parameters.Number(Fold);
        var folded = 0UL;
        foreach (var ordinal in RunOrdinals(parameters))
            folded = unchecked(ulong.RotateLeft(folded, turn) + AlgorithmClones.Digested(material, ordinal));

        return folded;
    }

    public ulong Derive(ulong seed, string domain, int ordinal, FormParameters parameters)
    {
        return DeriveWord(seed, SeededRandom.Hash(0, domain), ordinal, parameters);
    }

    public ulong DeriveWord(ulong seed, ulong domain, int ordinal, FormParameters parameters)
    {
        if (ordinal < 0)
            throw new ArgumentOutOfRangeException(nameof(ordinal), ordinal, "An ordinal counts from zero.");

        return Mixing(seed, domain, (ulong)ordinal, parameters);
    }

    private static IReadOnlyList<long> RunOrdinals(FormParameters parameters)
    {
        var runs = (int)parameters.Number(Runs);
        var first = parameters.Number(Base);
        List<long> ordinals = [];
        for (var run = 0; run < runs; run++) ordinals.Add(first + run);

        return ordinals;
    }

    private static MeaningValue WriteRotateLeft(IEngineTarget target, MeaningValue value, int count)
    {
        return target.Compute(
            MeaningEffect.Or, Word,
            [
                target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Count, count)]),
                target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Count, Bits - count)])
            ]);
    }

    private static MeaningValue Mixed(
        IEngineTarget target,
        MeaningValue seed,
        MeaningValue domain,
        MeaningValue ordinal,
        FormParameters parameters)
    {
        // Forced odd because a multiplication by an even value loses a bit every round.
        var multiplier = target.Compute(
            MeaningEffect.Or, Word,
            [target.Compute(MeaningEffect.Xor, Word, [seed, WriteRotateLeft(target, domain, (int)parameters.Number(Fold))]),
                target.Constant(Word, 1)]);

        var carried = target.Compute(
            MeaningEffect.Add, Word,
            [seed, target.Compute(MeaningEffect.Multiply, Word, [ordinal, multiplier])]);

        var turned = target.Compute(
            MeaningEffect.Xor, Word,
            [carried, WriteRotateLeft(target, carried, (int)parameters.Number(FirstRotation))]);

        var multiplied = target.Compute(MeaningEffect.Multiply, Word, [turned, multiplier]);

        return target.Compute(
            MeaningEffect.Xor, Word,
            [
                multiplied,
                target.Compute(
                    MeaningEffect.ShiftRight, Word,
                    [multiplied, target.Constant(Count, parameters.Number(LastShift))])
            ]);
    }

    private static ulong Mixing(ulong seed, ulong domain, ulong ordinal, FormParameters parameters)
    {
        var multiplier = (seed ^ ulong.RotateLeft(domain, (int)parameters.Number(Fold))) | 1UL;
        var carried = unchecked(seed + ordinal * multiplier);
        var turned = carried ^ ulong.RotateLeft(carried, (int)parameters.Number(FirstRotation));
        var multiplied = unchecked(turned * multiplier);

        return multiplied ^ (multiplied >> (int)parameters.Number(LastShift));
    }
}
