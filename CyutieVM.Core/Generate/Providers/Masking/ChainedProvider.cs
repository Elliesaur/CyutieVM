using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
///     A Masking form that stores a value through a chain of steps. Every class of every storage has its own chain.
/// </summary>
internal abstract class ChainedProvider : SiteKeyedProvider
{
    private const string Chained = "chain-of-steps";
    private const string Chain = "chain";
    private const string Spread = "second-word-shift";
    private const string Factor = "third-word-factor";
    private const int LeastSpread = 7;
    private const int SpreadSpan = 41;
    private const int LeastNearScatter = 9;
    private const int NearSpan = 21;
    private const int LeastFarScatter = 32;
    private const int FarSpan = 24;

    /// <summary>Gets the domain the parameters and the chains are drawn from.</summary>
    protected abstract ulong Domain { get; }

    public override FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);

        return Chosen(
            FormParameters.None
                .WithChoice(Relation, Chained)
                .WithNumber(MaskingSites.CoveredClasses, MaskingSites.Coverage())
                .WithNumber(MaskingSites.StoredConstant, unchecked((long)words.Next()))
                .WithNumber(MaskingSites.DerivationDomain, unchecked((long)words.Next()))
                .WithNumber(Chain, unchecked((long)words.Next()))
                .WithNumber(Spread, LeastSpread + (long)(words.Next() % SpreadSpan))
                .WithNumber(Factor, unchecked((long)(words.Next() | 1UL)))
                .WithNumber(NearScatter, LeastNearScatter + (long)(words.Next() % NearSpan))
                .WithNumber(FarScatter, LeastFarScatter + (long)(words.Next() % FarSpan))
                .WithNumber(RelationStorages.Count, RelationStorages.Chosen(words, chosenSoFar)));
    }

    protected override ulong Relate(ulong meant, LifetimeClass lifetime, ulong basis, FormParameters parameters)
    {
        return ChainOf(lifetime, parameters).Apply(meant ^ basis, FindKeys(basis, parameters));
    }

    protected override ulong Unrelate(ulong stored, LifetimeClass lifetime, ulong basis, FormParameters parameters)
    {
        return ChainOf(lifetime, parameters).Reversed().Apply(stored, FindKeys(basis, parameters)) ^ basis;
    }

    protected override IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteRelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy)
    {
        var key = WriteKeys(target, basis, parameters);
        var masked = MaskingSites.Mask(target, meant, basis, parameters, turnedBy);

        return PerChain(parameters, chain => chain.WriteApply(target, masked, key));
    }

    protected override IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteUnrelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy)
    {
        var key = WriteKeys(target, basis, parameters);

        return PerChain(
            parameters,
            chain => MaskingSites.Unmask(
                target, chain.Reversed().WriteApply(target, stored, key), basis, parameters, turnedBy));
    }

    /// <summary>Chooses the chain of one class.</summary>
    protected abstract MaskChain ChooseChain(WordStream words);

    private Dictionary<LifetimeClass, Func<MeaningValue>> PerChain(
        FormParameters parameters, Func<MaskChain, MeaningValue> write)
    {
        return StoredClasses.Every.ToDictionary(
            lifetime => lifetime, lifetime => (Func<MeaningValue>)(() => write(ChainOf(lifetime, parameters))));
    }

    private MaskChain ChainOf(LifetimeClass lifetime, FormParameters parameters)
    {
        return ChooseChain(new WordStream(
            unchecked((ulong)parameters.Number(Chain)), Domain + (ulong)StoredClasses.Ordinal(lifetime)));
    }

    // The basis itself is no key of a step. A step could cancel it and store one value alike at two locations.
    private static ulong[] FindKeys(ulong basis, FormParameters parameters)
    {
        return
        [
            unchecked(basis * basis) ^ (basis >> (int)parameters.Number(Spread)),
            unchecked(basis * (ulong)parameters.Number(Factor))
        ];
    }

    // A key is written only for a chain that takes it.
    private static Func<int, MeaningValue> WriteKeys(
        IEngineTarget target, MeaningValue basis, FormParameters parameters)
    {
        MeaningValue? squared = null;
        MeaningValue? scaled = null;

        return key => key == 0
            ? squared ??= Compute(
                target,
                MeaningEffect.Xor,
                Compute(target, MeaningEffect.Multiply, basis, basis),
                Compute(target, MeaningEffect.ShiftRight, basis, target.Constant(Word, parameters.Number(Spread))))
            : scaled ??= Compute(
                target, MeaningEffect.Multiply, basis, target.Constant(Word, parameters.Number(Factor)));
    }
}
