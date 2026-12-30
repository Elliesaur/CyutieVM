using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
/// Stores a value through an exclusive or and an add with two values from the site. Each class applies them in a
/// different order.
/// </summary>
internal sealed class XorAddPerSiteProvider : SiteKeyedProvider
{
    public const string Name = "xor-add-per-site";

    private const string Stepped = "exclusive-or-and-add";
    private const string Spread = "second-word-shift";
    private const int LeastSpread = 7;
    private const int SpreadSpan = 41;
    private const int LeastNearScatter = 11;
    private const int NearSpan = 19;
    private const int LeastFarScatter = 31;
    private const int FarSpan = 25;
    private const ulong Domain = 0x58_4F_52_41_44_44_53_54UL;

    public override string Form => Name;

    public override FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);

        return Chosen(
            FormParameters.None
                .WithChoice(Relation, Stepped)
                .WithNumber(MaskingSites.CoveredClasses, MaskingSites.Coverage())
                .WithNumber(MaskingSites.StoredConstant, unchecked((long)words.Next()))
                .WithNumber(MaskingSites.DerivationDomain, unchecked((long)words.Next()))
                .WithNumber(Spread, LeastSpread + (long)(words.Next() % SpreadSpan))
                .WithNumber(NearScatter, LeastNearScatter + (long)(words.Next() % NearSpan))
                .WithNumber(FarScatter, LeastFarScatter + (long)(words.Next() % FarSpan))
                .WithNumber(RelationStorages.Count, RelationStorages.Chosen(words, chosenSoFar)));
    }

    protected override ulong Relate(ulong meant, LifetimeClass lifetime, ulong basis, FormParameters parameters)
    {
        var second = Second(basis, parameters);

        return lifetime switch
        {
            LifetimeClass.Temporary => unchecked((meant ^ basis) + second),
            LifetimeClass.Activation => unchecked((meant ^ basis) - second),
            LifetimeClass.Dynamic => unchecked(~(meant ^ second) + basis),
            LifetimeClass.Constant => unchecked((meant ^ second) - basis),
            _ => throw NoRelation(lifetime)
        };
    }

    protected override ulong Unrelate(ulong stored, LifetimeClass lifetime, ulong basis, FormParameters parameters)
    {
        var second = Second(basis, parameters);

        return lifetime switch
        {
            LifetimeClass.Temporary => unchecked(stored - second) ^ basis,
            LifetimeClass.Activation => unchecked(stored + second) ^ basis,
            LifetimeClass.Dynamic => ~unchecked(stored - basis) ^ second,
            LifetimeClass.Constant => unchecked(stored + basis) ^ second,
            _ => throw NoRelation(lifetime)
        };
    }

    protected override IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteRelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy)
    {
        var second = WriteSecond(target, basis, parameters);

        return new Dictionary<LifetimeClass, Func<MeaningValue>>
        {
            [LifetimeClass.Temporary] = () => WordMasks.Sum(target, Masked(basis), second),
            [LifetimeClass.Activation] = () => Compute(target, MeaningEffect.Subtract, Masked(basis), second),
            [LifetimeClass.Dynamic] = () => WordMasks.Sum(target, WordMasks.Not(target, Masked(second)), basis),
            [LifetimeClass.Constant] = () => Compute(target, MeaningEffect.Subtract, Masked(second), basis)
        };

        MeaningValue Masked(MeaningValue by)
        {
            return MaskingSites.Mask(target, meant, by, parameters, turnedBy);
        }
    }

    protected override IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteUnrelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy)
    {
        var second = WriteSecond(target, basis, parameters);

        return new Dictionary<LifetimeClass, Func<MeaningValue>>
        {
            [LifetimeClass.Temporary] = () => Unmasked(Less(second), basis),
            [LifetimeClass.Activation] = () => Unmasked(WordMasks.Sum(target, stored, second), basis),
            [LifetimeClass.Dynamic] = () => Unmasked(WordMasks.Not(target, Less(basis)), second),
            [LifetimeClass.Constant] = () => Unmasked(WordMasks.Sum(target, stored, basis), second)
        };

        MeaningValue Less(MeaningValue by)
        {
            return Compute(target, MeaningEffect.Subtract, stored, by);
        }

        MeaningValue Unmasked(MeaningValue word, MeaningValue by)
        {
            return MaskingSites.Unmask(target, word, by, parameters, turnedBy);
        }
    }

    private static ulong Second(ulong basis, FormParameters parameters)
    {
        return (unchecked(basis * basis) ^ (basis >> (int)parameters.Number(Spread))) | 1UL;
    }

    private static MeaningValue WriteSecond(IEngineTarget target, MeaningValue basis, FormParameters parameters)
    {
        return WordMasks.Either(
            target,
            Compute(
                target,
                MeaningEffect.Xor,
                Compute(target, MeaningEffect.Multiply, basis, basis),
                Compute(target, MeaningEffect.ShiftRight, basis, target.Constant(Word, parameters.Number(Spread)))),
            target.Constant(Word, 1));
    }
}
