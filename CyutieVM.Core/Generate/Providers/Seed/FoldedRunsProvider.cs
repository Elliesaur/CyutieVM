using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>Folds the seed out of several digests and keeps it in one location.</summary>
internal sealed class FoldedRunsProvider : FoldedSeedProvider
{
    public const string Name = "folded-runs";

    private const string SeedState = "foldedSeed";

    private const string Mix = "mixing";
    private const string FirstRotation = "first-turn";
    private const string LastShift = "last-shift";

    public override string Form => Name;

    protected override ulong Domain => 0x46_4F_4C_44_45_44_52_4EUL;

    public override ulong DeriveWord(ulong seed, ulong domain, int ordinal, FormParameters parameters)
    {
        AssertOrdinal(ordinal);

        return Mixing(seed, domain, (ulong)ordinal, parameters);
    }

    protected override FormParameters Extended(FormParameters parameters, WordStream words)
    {
        return parameters
            .WithChoice(Mix, "turned")
            .WithNumber(FirstRotation, 13 + (long)(words.Next() % 19))
            .WithNumber(LastShift, 17 + (long)(words.Next() % 15));
    }

    protected override IKeptSecret DeclareSecret(IEngineTarget target, FormParameters parameters)
    {
        return new WholeSeed(target.DeclareState(SeedState, Word), parameters);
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

    private sealed class WholeSeed : IKeptSecret
    {
        private readonly ApiState _held;
        private readonly FormParameters _parameters;

        public WholeSeed(ApiState held, FormParameters parameters)
        {
            _held = held;
            _parameters = parameters;
        }

        public void WriteKept(IEngineTarget target, MeaningValue seed)
        {
            target.Write(_held, seed);
        }

        public MeaningValue WriteWord(IEngineTarget target, MeaningValue domain, MeaningValue ordinal)
        {
            return Mixed(target, target.Read(_held), domain, ordinal, _parameters);
        }
    }
}
