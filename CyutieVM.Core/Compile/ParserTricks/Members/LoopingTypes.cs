using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts a modifier on the locals of every method that names a type made of itself.</summary>
internal sealed class LoopingTypes : LocalModifierTrick
{
    public override string Name => "looping-types";

    protected override bool EveryMethod => true;

    protected override byte[] CreateModifiers(ImageEditor image)
    {
        var self = image.EncodeType(TableIndex.TypeSpec, (uint)image.Rows<TypeSpecificationRow>().Count + 1);

        return [0x20, .. image.AddTypeSpecification([0x1D, 0x20, .. self, 0x08])];
    }
}
