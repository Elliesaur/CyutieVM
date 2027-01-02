using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>
///     Splits the seed into five shares that are new in each run. Any three of them derive a word together and the seed
///     is never put back together.
/// </summary>
internal sealed class ThreeSharesProvider : FoldedSeedProvider
{
    public const string Name = "any-three-shares";

    private const string PointOf = "share-point-";

    private const int Shares = 5;
    private const int Parts = 2;
    private const ulong Points = 61;

    /// <summary>Each row names the three shares one way of deriving uses.</summary>
    private static readonly int[][] Trios = [[0, 1, 3], [1, 2, 4], [2, 3, 0], [3, 4, 1], [4, 0, 2]];

    public override string Form => Name;

    protected override ulong Domain => 0x54_48_52_45_45_53_48_41UL;

    public override ulong DeriveWord(ulong seed, ulong domain, int ordinal, FormParameters parameters)
    {
        AssertOrdinal(ordinal);
        var mixer = new WordMixer(parameters);
        var asked = mixer.Mix(domain, (ulong)ordinal);
        var word = 0UL;
        for (var part = 0; part < Parts; part++)
            word |= PartOf(seed, part) * PartOf(asked, part) % SmallField.Prime << (part * SmallField.Bits);

        return mixer.Mix(word, asked);
    }

    protected override FormParameters Extended(FormParameters parameters, WordStream words)
    {
        HashSet<ulong> taken = [];
        for (var share = 0; share < Shares; share++)
        {
            ulong point;
            do point = 1 + words.Next() % Points;
            while (!taken.Add(point));

            parameters = parameters.WithNumber(PointOf + share, (long)point);
        }

        return WordMixer.Choose(parameters, words);
    }

    protected override IKeptSecret DeclareSecret(IEngineTarget target, FormParameters parameters)
    {
        return new SharedSeed(target, parameters);
    }

    // The top bits only reach the word through the mixer.
    private static ulong PartOf(ulong word, int part)
    {
        return (word >> (part * SmallField.Bits) & SmallField.Prime) % SmallField.Prime;
    }

    // The weight of a share when three of them stand for the value at zero.
    private static ulong WeightOf(FormParameters parameters, int[] trio, int share)
    {
        var own = (ulong)parameters.Number(PointOf + share);
        var weight = 1UL;
        foreach (var other in trio.Where(one => one != share))
        {
            var point = (ulong)parameters.Number(PointOf + other);
            weight = weight * point % SmallField.Prime;
            var distance = (point + SmallField.Prime - own) % SmallField.Prime;
            weight = weight * SmallField.Inverse(distance) % SmallField.Prime;
        }

        return weight;
    }

    private sealed class SharedSeed : IKeptSecret
    {
        private readonly FormParameters _parameters;
        private readonly WordMixer _mixer;
        private readonly ApiState _shares;
        private readonly ApiState _drawn;
        private readonly ApiMethod _adds;

        public SharedSeed(IEngineTarget target, FormParameters parameters)
        {
            _parameters = parameters;
            _mixer = new WordMixer(parameters);
            _shares = target.DeclareExtent("seedShares", Word, Shares * Parts);
            _drawn = target.DeclareState("sharesDrawn", Word);
            _adds = target.DeclareRoutine("addsAShare", Word, [Word, Word, Word, Word]);
            WriteAdds(target);
        }

        public void WriteKept(IEngineTarget target, MeaningValue seed)
        {
            for (var part = 0; part < Parts; part++)
            {
                var first = Part(target, Draw(target, seed), 0);
                var second = Part(target, Draw(target, seed), 1);
                for (var share = 0; share < Shares; share++)
                {
                    var point = target.Constant(Word, _parameters.Number(PointOf + share));
                    var slope = WordMasks.Sum(target, first, SmallField.WriteProduct(target, second, point));
                    var value = WordMasks.Sum(
                        target,
                        Part(target, seed, part),
                        SmallField.WriteProduct(target, SmallField.WriteReduced(target, slope), point));
                    target.Write(
                        _shares,
                        SmallField.WriteReduced(target, value),
                        target.Constant(Word, share * Parts + part));
                }
            }
        }

        public MeaningValue WriteWord(IEngineTarget target, MeaningValue domain, MeaningValue ordinal)
        {
            var asked = _mixer.WriteMix(target, domain, ordinal);
            var which = target.Compute(
                MeaningEffect.ShiftRight,
                Word,
                [
                    target.Compute(
                        MeaningEffect.Multiply,
                        Word,
                        [Shifted(target, Draw(target, asked), 32), target.Constant(Word, Trios.Length)]),
                    target.Constant(Word, 32)
                ]);
            for (var at = 0; at < Trios.Length - 1; at++)
            {
                var next = target.Label();
                target.GoToWhen(
                    target.Compare(MeaningRelation.Equal, which, target.Constant(Word, at)), false, next);
                target.Return(WriteTogether(target, asked, Trios[at]));
                target.Mark(next);
            }

            return WriteTogether(target, asked, Trios[^1]);
        }

        private MeaningValue WriteTogether(IEngineTarget target, MeaningValue asked, int[] trio)
        {
            var sum = target.Constant(Word, 0);
            foreach (var share in trio)
                sum = target.Call(
                          _adds,
                          [
                              asked,
                              target.Constant(Word, share * Parts),
                              target.Constant(Word, (long)WeightOf(_parameters, trio, share)),
                              sum
                          ])
                      ?? throw new EmissionException("The sum of the shares is an integer and none was returned.");

            return _mixer.WriteMix(target, sum, asked);
        }

        // A share is multiplied before it is added. No sum is ever the seed.
        private void WriteAdds(IEngineTarget target)
        {
            var received = target.Begin(_adds);
            var (asked, at, weight) = received;
            var sum = received[3];
            var word = target.Constant(Word, 0);
            for (var part = 0; part < Parts; part++)
            {
                var share = target.Read(_shares, WordMasks.Sum(target, at, target.Constant(Word, part)));
                var given = SmallField.WriteProduct(
                    target, SmallField.WriteProduct(target, share, Part(target, asked, part)), weight);
                var added = SmallField.WriteReduced(target, WordMasks.Sum(target, given, Part(target, sum, part)));
                word = WordMasks.Either(
                    target,
                    word,
                    target.Compute(
                        MeaningEffect.ShiftLeft, Word, [added, target.Constant(Word, part * SmallField.Bits)]));
            }

            target.Return(word);
            target.End();
        }

        // The place of the stack differs from run to run.
        private MeaningValue Draw(IEngineTarget target, MeaningValue with)
        {
            var drawn = _mixer.WriteMix(
                target, target.Compute(MeaningEffect.Xor, Word, [target.Read(_drawn), target.FrameWord()]), with);
            target.Write(_drawn, drawn);

            return drawn;
        }

        private static MeaningValue Part(IEngineTarget target, MeaningValue word, int part)
        {
            return SmallField.WriteReduced(
                target,
                WordMasks.Both(
                    target,
                    Shifted(target, word, part * SmallField.Bits),
                    target.Constant(Word, (long)SmallField.Prime)));
        }

        private static MeaningValue Shifted(IEngineTarget target, MeaningValue word, int by)
        {
            return by == 0
                ? word
                : target.Compute(MeaningEffect.ShiftRight, Word, [word, target.Constant(Word, by)]);
        }
    }
}
