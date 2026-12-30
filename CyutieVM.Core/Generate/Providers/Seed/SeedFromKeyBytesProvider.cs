using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>Recovers the seed from the material of this form in one run of the stored digest.</summary>
internal sealed class SeedFromKeyBytesProvider : ISeedForm
{
    public const string Name = "recovered-from-material";

    private const string DigestCapability = "reaches-blake2s";

    private const string DerivesWords = "derives-words";

    private const string RecoverSeedRoutine = "recoverSeed";
    private const string DeriveValueRoutine = "deriveWord";

    private const string SeedState = "recoveredSeed";

    private const string SeedStorage = "carries-the-seed";
    private const string Mix = "mixing";
    private const string Runs = "key-words";
    private const string Run = "first-run-ordinal";
    private const string DomainShift = "domain-shift";
    private const string FirstShift = "first-shift";
    private const string SecondShift = "second-shift";

    private const long SingleRun = 1;

    private const int StoredWords = 4;

    private const int WordBytes = 8;

    private const ulong Domain = 0x57_48_4F_4C_45_52_55_4EUL;

    private const ulong KeyDomain = 0x4B_45_59_4D_41_54_54_52UL;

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
            .WithChoice(SeedStorage, "one-run")
            .WithChoice(Mix, "multiplied")
            .WithNumber(Runs, SingleRun)
            .WithNumber(Run, 1 + (long)(words.Next() % 251))
            .WithNumber(DomainShift, 33 + (long)(words.Next() % 15))
            .WithNumber(FirstShift, 25 + (long)(words.Next() % 15))
            .WithNumber(SecondShift, 21 + (long)(words.Next() % 15));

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

        var recovered = target.Call(digest, [material, target.Constant(Word, parameters.Number(Run))])
            ?? throw new EmissionException("The stored digest is an integer and this host call returned none.");

        target.Write(held, recovered);
        target.Return(recovered);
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
        var runs = (int)parameters.Number(Runs);
        var written = new byte[WordBytes * (runs + StoredWords)];
        var run = unchecked((ulong)parameters.Number(Run));
        for (var at = 0; at < WordBytes * runs; at++) written[at] = (byte)(run >> (at * 8));

        var words = new WordStream(seed, KeyDomain);
        for (var word = 0; word < StoredWords; word++)
        {
            var carried = words.Next();
            for (var by = 0; by < WordBytes; by++)
                written[WordBytes * (runs + word) + by] = (byte)(carried >> (by * 8));
        }

        return SeedBytes.PrependWatermark(parameters, written);
    }

    public ulong Recovered(ulong seed, FormParameters parameters)
    {
        return AlgorithmClones.Digested(WriteKeyBytes(seed, parameters), parameters.Number(Run));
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

    private static MeaningValue Mixed(
        IEngineTarget target,
        MeaningValue seed,
        MeaningValue domain,
        MeaningValue ordinal,
        FormParameters parameters)
    {
        var shifted = target.Compute(
            MeaningEffect.ShiftLeft, Word, [domain, target.Constant(Count, parameters.Number(DomainShift))]);

        // Forced odd because a multiplication by an even value loses a bit every round.
        var multiplier = target.Compute(
            MeaningEffect.Or, Word,
            [target.Compute(MeaningEffect.Xor, Word, [seed, shifted]), target.Constant(Word, 1)]);

        var carried = target.Compute(
            MeaningEffect.Add, Word,
            [seed, target.Compute(MeaningEffect.Multiply, Word, [ordinal, multiplier])]);

        var folded = target.Compute(
            MeaningEffect.Multiply, Word,
            [
                target.Compute(
                    MeaningEffect.Xor, Word, [carried, Lowered(target, carried, parameters, FirstShift)]),
                multiplier
            ]);

        return target.Compute(
            MeaningEffect.Xor, Word, [folded, Lowered(target, folded, parameters, SecondShift)]);
    }

    private static MeaningValue Lowered(
        IEngineTarget target, MeaningValue value, FormParameters parameters, string shift)
    {
        return target.Compute(
            MeaningEffect.ShiftRight, Word, [value, target.Constant(Count, parameters.Number(shift))]);
    }

    private static ulong Mixing(ulong seed, ulong domain, ulong ordinal, FormParameters parameters)
    {
        var multiplier = (seed ^ (domain << (int)parameters.Number(DomainShift))) | 1UL;
        var carried = unchecked(seed + ordinal * multiplier);
        var folded = unchecked((carried ^ (carried >> (int)parameters.Number(FirstShift))) * multiplier);

        return folded ^ (folded >> (int)parameters.Number(SecondShift));
    }
}
