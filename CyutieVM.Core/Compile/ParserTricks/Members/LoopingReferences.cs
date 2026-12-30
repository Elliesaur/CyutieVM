using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts a modifier on a local that refers to two type references nested in each other.</summary>
internal sealed class LoopingReferences : LocalModifierTrick
{
    public override string Name => "looping-references";

    protected override byte[] CreateModifiers(ImageEditor image)
    {
        var first = (uint)image.Rows<TypeReferenceRow>().Count + 1;
        image.Add(new TypeReferenceRow(
            image.Encode(CodedIndex.ResolutionScope, TableIndex.TypeRef, first + 1), image.AddName(), 0));
        image.Add(new TypeReferenceRow(
            image.Encode(CodedIndex.ResolutionScope, TableIndex.TypeRef, first), image.AddName(), 0));

        return [0x20, .. image.EncodeType(TableIndex.TypeRef, first)];
    }
}
