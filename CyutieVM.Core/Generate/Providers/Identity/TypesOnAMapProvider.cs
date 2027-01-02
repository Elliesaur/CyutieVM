using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>
///     Stores a type as a place on a hidden map. A test about a base or an interface asks for an area of it.
/// </summary>
internal sealed class TypesOnAMapProvider : ProductMarkProvider, IFamilyForm, IFitsSet
{
    public const string Name = "types-on-a-map";

    public const string MapSeed = "map-seed";

    public const string TagFactor = "tag-factor";

    public override string Form => Name;

    protected override ulong Domain => 0x54_59_50_45_53_4D_41_50UL;

    protected override string TypeDecided => "a-place-on-a-map";

    protected override int UndoingCost => 2;

    public string? GetMisfitReason(RequirementSet set)
    {
        return set.TypesNamed <= FamilyMap.MostTypes
            ? null
            : $"It has room for {FamilyMap.MostTypes} types and the program uses {set.TypesNamed}";
    }

    public ITypeTags TagsOver(TypeFamilies families, FormParameters parameters)
    {
        return new FamilyMap(families, parameters);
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
            .WithNumber(MapSeed, (long)words.Next())
            .WithNumber(TagFactor, (long)(words.Next() | 1UL));
    }

    protected override void WriteSameType(IEngineTarget target, ApiMethod same, FormParameters parameters)
    {
        var (stored, key) = target.Begin(same);
        var factor = ZMod64.Inverse((ulong)parameters.Number(TagFactor));
        var place = target.Compute(
            MeaningEffect.Add,
            Word,
            [
                target.Compute(MeaningEffect.Multiply, Word, [stored, target.Constant(Word, (long)factor)]),
                target.Constant(Word, unchecked((long)FamilyMap.Nothing))
            ]);

        target.Return(WordMasks.Same(target, place, key));
        target.End();
    }
}
