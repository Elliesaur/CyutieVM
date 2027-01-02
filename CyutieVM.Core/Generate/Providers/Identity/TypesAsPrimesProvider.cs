using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>
///     Stores a type as a product of primes. One prime belongs to the type and the others to the bases and interfaces
///     it shares with other types.
/// </summary>
internal sealed class TypesAsPrimesProvider : ProductMarkProvider, IFamilyForm, IFitsSet
{
    public const string Name = "types-as-primes";

    public const string PrimeSeed = "prime-seed";

    public const string TagFactor = "tag-factor";

    public override string Form => Name;

    protected override ulong Domain => 0x50_52_49_4D_45_54_59_50UL;

    protected override string TypeDecided => "a-product-of-primes";

    protected override int UndoingCost => 3;

    public string? GetMisfitReason(RequirementSet set)
    {
        return set.TypesNamed <= FamilyPrimes.MostTypes
            ? null
            : $"It has room for {FamilyPrimes.MostTypes} types and the program uses {set.TypesNamed}";
    }

    public ITypeTags TagsOver(TypeFamilies families, FormParameters parameters)
    {
        return new FamilyPrimes(families, parameters);
    }

    /// <summary>Returns the key of a type that shares no base or interface.</summary>
    public override long KeyOf(int type, FormParameters parameters)
    {
        return TagsOver(TypeFamilies.None, parameters).KeyOf(type, type);
    }

    /// <summary>Returns the stored value of a type that shares no base or interface.</summary>
    public override long TagFor(int type, FormParameters parameters)
    {
        return TagsOver(TypeFamilies.None, parameters).TagFor(type, type);
    }

    protected override FormParameters WithTypeNumbers(
        FormParameters parameters, WordStream words, RequirementSet set)
    {
        return parameters
            .WithNumber(Identities.TypeCount, TypeCountFor(words, set))
            .WithNumber(PrimeSeed, (long)words.Next())
            .WithNumber(TagFactor, (long)(words.Next() | 1UL));
    }

    protected override void WriteSameType(IEngineTarget target, ApiMethod same, FormParameters parameters)
    {
        var (stored, key) = target.Begin(same);
        var factor = ZMod64.Inverse((ulong)parameters.Number(TagFactor));
        var product = target.Compute(
            MeaningEffect.Add,
            Word,
            [
                target.Compute(MeaningEffect.Multiply, Word, [stored, target.Constant(Word, (long)factor)]),
                target.Constant(Word, (long)FamilyPrimes.NothingOf(parameters))
            ]);

        target.Return(
            WordMasks.Same(
                target,
                target.Compute(MeaningEffect.Multiply, Word, [product, key]),
                target.Constant(Word, 1)));

        target.End();
    }
}
