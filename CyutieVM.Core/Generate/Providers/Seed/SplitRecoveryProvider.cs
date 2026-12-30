using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>
/// Recovers the seed by combining two runs of the stored digest. The bytes of one run do not yield it.
/// </summary>
internal sealed class SplitRecoveryProvider : ISeedForm
{
    public const string Name = "split-recovery";

    private const string DigestCapability = "reaches-blake2s";

    private const string DerivesWords = "derives-words";

    private const string RecoverSeedRoutine = "recoverSeed";
    private const string DeriveValueRoutine = "deriveWord";

    private const string FirstHalf = "firstHalf";

    private const string SecondHalf = "secondHalf";

    private const string SeedStorage = "carries-the-seed";
    private const string Mix = "mixing";
    private const string Combines = "combines-the-runs";
    private const string Runs = "key-words";
    private const string FirstRun = "first-run-ordinal";
    private const string SecondRun = "second-run-ordinal";
    private const string DomainShift = "domain-shift";
    private const string FirstRotation = "first-rotation";
    private const string SecondRotation = "second-rotation";
    private const string ThirdRotation = "third-rotation";

    private const string Xored = "xor";

    private const string Added = "add";

    private const long TwoRuns = 2;

    private const long FirstOrigin = 1;

    private const long SecondOrigin = 257;

    private const long RunSpan = 251;

    private const int StoredWords = 4;

    private const int WordBytes = 8;

    private const long Width = 64;

    private const ulong Domain = 0x53_50_4C_49_54_52_55_4EUL;

    private const ulong KeyDomain = 0x53_50_4C_49_54_4D_41_54UL;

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
        var combines = words.Next() % 2 == 0 ? Xored : Added;
        var first = FirstOrigin + (long)(words.Next() % (ulong)RunSpan);
        var second = Beside(first, words.Next(), words.Next());
        var parameters = FormParameters.None
            .WithChoice(SeedStorage, "two-runs")
            .WithChoice(Mix, "rotated")
            .WithChoice(Combines, combines)
            .WithNumber(Runs, TwoRuns)
            .WithNumber(FirstRun, first)
            .WithNumber(SecondRun, second)
            .WithNumber(DomainShift, 33 + (long)(words.Next() % 15))
            .WithNumber(FirstRotation, 7 + (long)(words.Next() % 19))
            .WithNumber(SecondRotation, 13 + (long)(words.Next() % 19))
            .WithNumber(ThirdRotation, 17 + (long)(words.Next() % 19));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var digest = AlgorithmPrimitives.Declare(target, AlgorithmPrimitives.KeyedDigest);
        var carried = StoredKeyBytes.Declare(target);
        var first = target.DeclareState(FirstHalf, Word);
        var second = target.DeclareState(SecondHalf, Word);

        var recovers = target.DeclareRoutine(RecoverSeedRoutine, Word, []);
        target.Begin(recovers);
        var material = target.Call(carried, [])
            ?? throw new EmissionException("The material is a host run and this host call returned none.");

        target.Write(first, Run(target, digest, material, parameters.Number(FirstRun)));
        target.Write(second, Run(target, digest, material, parameters.Number(SecondRun)));
        target.Return(
            Combining(target, target.Read(first), target.Read(second), parameters.Choice(Combines)));
        target.End();

        var derives = target.DeclareRoutine(DeriveValueRoutine, Word, [Word, Word]);
        var (domain, number) = target.Begin(derives);
        var recovered = Combining(
            target, target.Read(first), target.Read(second), parameters.Choice(Combines));

        target.Return(Mixed(target, recovered, domain, number, parameters));
        target.End();

        build.Publish(
            Requirement.Seed,
            EngineApi.Empty.Exposing(DigestCapability, recovers).Exposing(DerivesWords, derives));
    }

    public IReadOnlyList<byte> WriteKeyBytes(ulong seed, FormParameters parameters)
    {
        long[] runs = [parameters.Number(FirstRun), parameters.Number(SecondRun)];
        var reads = (int)parameters.Number(Runs);
        var written = new byte[WordBytes * (reads + StoredWords)];
        for (var at = 0; at < WordBytes * reads; at++)
            written[at] = (byte)(unchecked((ulong)runs[at / WordBytes]) >> (at % WordBytes * 8));

        var words = new WordStream(seed, KeyDomain);
        for (var word = 0; word < StoredWords; word++)
        {
            var carried = words.Next();
            for (var by = 0; by < WordBytes; by++)
                written[WordBytes * (reads + word) + by] = (byte)(carried >> (by * 8));
        }

        return SeedBytes.PrependWatermark(parameters, written);
    }

    public ulong Recovered(ulong seed, FormParameters parameters)
    {
        var material = WriteKeyBytes(seed, parameters);
        var first = AlgorithmClones.Digested(material, parameters.Number(FirstRun));
        var second = AlgorithmClones.Digested(material, parameters.Number(SecondRun));

        return Combination(parameters.Choice(Combines)) is MeaningEffect.Xor
            ? first ^ second
            : unchecked(first + second);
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

    private static long Beside(long first, ulong apart, ulong place)
    {
        var word = (first + 1 + (long)(apart % (ulong)(AlgorithmClones.Words - 1))) % AlgorithmClones.Words;
        var step = (word - (SecondOrigin % AlgorithmClones.Words) + AlgorithmClones.Words) % AlgorithmClones.Words;
        var places = ((RunSpan - 1 - step) / AlgorithmClones.Words) + 1;

        return SecondOrigin + step + (AlgorithmClones.Words * (long)(place % (ulong)places));
    }

    private static MeaningValue Run(
        IEngineTarget target, ApiMethod digest, MeaningValue material, long run)
    {
        return target.Call(digest, [material, target.Constant(Word, run)])
            ?? throw new EmissionException("The stored digest is an integer and this host call returned none.");
    }

    private static MeaningValue Combining(
        IEngineTarget target, MeaningValue first, MeaningValue second, string by)
    {
        return target.Compute(Combination(by), Word, [first, second]);
    }

    private static MeaningEffect Combination(string by)
    {
        return by switch
        {
            Xored => MeaningEffect.Xor,
            Added => MeaningEffect.Add,
            _ => throw new FormCompositionException(
                $"The Seed form '{Name}' combines its runs by '{Xored}' or by '{Added}' but this description names "
                + $"'{by}'.")
        };
    }

    private static MeaningValue Mixed(
        IEngineTarget target,
        MeaningValue seed,
        MeaningValue domain,
        MeaningValue ordinal,
        FormParameters parameters)
    {
        var carried = target.Compute(
            MeaningEffect.Add, Word,
            [
                seed,
                target.Compute(
                    MeaningEffect.ShiftLeft, Word,
                    [domain, target.Constant(Count, parameters.Number(DomainShift))])
            ]);

        var folded = target.Compute(
            MeaningEffect.Xor, Word,
            [WriteRotateLeft(target, carried, parameters.Number(FirstRotation)), ordinal]);

        var settled = target.Compute(
            MeaningEffect.Add, Word,
            [WriteRotateLeft(target, folded, parameters.Number(SecondRotation)), carried]);

        return target.Compute(
            MeaningEffect.Xor, Word,
            [settled, WriteRotateLeft(target, settled, parameters.Number(ThirdRotation))]);
    }

    private static MeaningValue WriteRotateLeft(IEngineTarget target, MeaningValue value, long by)
    {
        var up = target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Count, by)]);
        var down = target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Count, Width - by)]);

        return target.Compute(MeaningEffect.Or, Word, [up, down]);
    }

    private static ulong Mixing(ulong seed, ulong domain, ulong ordinal, FormParameters parameters)
    {
        var carried = unchecked(seed + (domain << (int)parameters.Number(DomainShift)));
        var folded = RotateLeft(carried, parameters.Number(FirstRotation)) ^ ordinal;
        var settled = unchecked(RotateLeft(folded, parameters.Number(SecondRotation)) + carried);

        return settled ^ RotateLeft(settled, parameters.Number(ThirdRotation));
    }

    private static ulong RotateLeft(ulong value, long by)
    {
        return (value << (int)by) | (value >> (int)(Width - by));
    }
}
