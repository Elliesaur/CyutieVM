using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>Stores a value rotated by a value from the site with a different composition for each class.</summary>
internal sealed class XorRotatePerSiteProvider : SiteKeyedProvider
{
    public const string Name = "xor-rotate-per-site";

    private const string Rotated = "turn-around-a-word";
    private const string Turning = "turning";
    private const string Leftwards = "left";
    private const string Rightwards = "right";
    private const string CountShift = "count-shift";
    private const long Width = 64;
    private const long Counted = 63;
    private const int LeastCountShift = 1;
    private const int CountSpan = 31;
    private const int LeastNearScatter = 13;
    private const int NearSpan = 19;
    private const int LeastFarScatter = 33;
    private const int FarSpan = 23;
    private const ulong Domain = 0x54_55_52_4E_53_49_54_45UL;

    public override string Form => Name;

    public override FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);

        return Chosen(
            FormParameters.None
                .WithChoice(Relation, Rotated)
                .WithChoice(Turning, (words.Next() & 1UL) == 0 ? Leftwards : Rightwards)
                .WithNumber(MaskingSites.CoveredClasses, MaskingSites.Coverage())
                .WithNumber(MaskingSites.StoredConstant, unchecked((long)words.Next()))
                .WithNumber(MaskingSites.DerivationDomain, unchecked((long)words.Next()))
                .WithNumber(CountShift, LeastCountShift + (long)(words.Next() % CountSpan))
                .WithNumber(NearScatter, LeastNearScatter + (long)(words.Next() % NearSpan))
                .WithNumber(FarScatter, LeastFarScatter + (long)(words.Next() % FarSpan))
                .WithNumber(RelationStorages.Count, RelationStorages.Chosen(words, chosenSoFar)));
    }

    protected override ulong Relate(ulong meant, LifetimeClass lifetime, ulong basis, FormParameters parameters)
    {
        var turned = BitOperations.RotateLeft(meant ^ basis, Turns(basis, parameters));
        var moved = basis | 1UL;

        return lifetime switch
        {
            LifetimeClass.Temporary => unchecked(turned + moved),
            LifetimeClass.Activation => unchecked(turned - moved),
            LifetimeClass.Dynamic => unchecked(~turned + moved),
            LifetimeClass.Constant => turned ^ moved,
            _ => throw NoRelation(lifetime)
        };
    }

    protected override ulong Unrelate(ulong stored, LifetimeClass lifetime, ulong basis, FormParameters parameters)
    {
        var moved = basis | 1UL;
        var turned = lifetime switch
        {
            LifetimeClass.Temporary => unchecked(stored - moved),
            LifetimeClass.Activation => unchecked(stored + moved),
            LifetimeClass.Dynamic => ~unchecked(stored - moved),
            LifetimeClass.Constant => stored ^ moved,
            _ => throw NoRelation(lifetime)
        };

        return BitOperations.RotateRight(turned, Turns(basis, parameters)) ^ basis;
    }

    protected override IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteRelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy)
    {
        var count = WriteCount(target, basis, parameters);
        var moved = WordMasks.Either(target, basis, target.Constant(Word, 1));
        MeaningValue? turned = null;

        return new Dictionary<LifetimeClass, Func<MeaningValue>>
        {
            [LifetimeClass.Temporary] = () => WordMasks.Sum(target, Turned(), moved),
            [LifetimeClass.Activation] = () => Compute(target, MeaningEffect.Subtract, Turned(), moved),
            [LifetimeClass.Dynamic] = () => WordMasks.Sum(target, WordMasks.Not(target, Turned()), moved),
            [LifetimeClass.Constant] = () => Compute(target, MeaningEffect.Xor, Turned(), moved)
        };

        MeaningValue Turned()
        {
            return turned ??= WriteRotation(
                target,
                MaskingSites.Mask(target, meant, basis, parameters, turnedBy),
                IsLeftward(parameters) ? count : WriteBack(target, count));
        }
    }

    protected override IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteUnrelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy)
    {
        var count = WriteCount(target, basis, parameters);
        var moved = WordMasks.Either(target, basis, target.Constant(Word, 1));

        return new Dictionary<LifetimeClass, Func<MeaningValue>>
        {
            [LifetimeClass.Temporary] = () => Unmasked(Compute(target, MeaningEffect.Subtract, stored, moved)),
            [LifetimeClass.Activation] = () => Unmasked(WordMasks.Sum(target, stored, moved)),
            [LifetimeClass.Dynamic] = () => Unmasked(
                WordMasks.Not(target, Compute(target, MeaningEffect.Subtract, stored, moved))),
            [LifetimeClass.Constant] = () => Unmasked(Compute(target, MeaningEffect.Xor, stored, moved))
        };

        MeaningValue Unmasked(MeaningValue turned)
        {
            var word = WriteRotation(target, turned, IsLeftward(parameters) ? WriteBack(target, count) : count);

            return MaskingSites.Unmask(target, word, basis, parameters, turnedBy);
        }
    }

    // How far to the left a value turns. The count is odd and never zero.
    private static int Turns(ulong basis, FormParameters parameters)
    {
        var count = (int)(((basis >> (int)parameters.Number(CountShift)) & (ulong)Counted) | 1UL);

        return IsLeftward(parameters) ? count : (int)Width - count;
    }

    private static bool IsLeftward(FormParameters parameters)
    {
        return string.Equals(parameters.Choice(Turning), Leftwards, StringComparison.Ordinal);
    }

    private static MeaningValue WriteCount(IEngineTarget target, MeaningValue basis, FormParameters parameters)
    {
        return WordMasks.Either(
            target,
            WordMasks.Both(
                target,
                Compute(
                    target, MeaningEffect.ShiftRight, basis, target.Constant(Word, parameters.Number(CountShift))),
                target.Constant(Word, Counted)),
            target.Constant(Word, 1));
    }

    private static MeaningValue WriteRotation(IEngineTarget target, MeaningValue value, MeaningValue count)
    {
        return WordMasks.Either(
            target,
            Compute(target, MeaningEffect.ShiftLeft, value, count),
            Compute(target, MeaningEffect.ShiftRight, value, WriteBack(target, count)));
    }

    private static MeaningValue WriteBack(IEngineTarget target, MeaningValue count)
    {
        return WordMasks.Both(
            target,
            Compute(target, MeaningEffect.Subtract, target.Constant(Word, Width), count),
            target.Constant(Word, Counted));
    }
}
