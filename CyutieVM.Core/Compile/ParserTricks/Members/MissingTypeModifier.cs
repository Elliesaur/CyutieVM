using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts a modifier with no type on every generic type the program names.</summary>
internal sealed class MissingTypeModifier : ImageTrick
{
    public override string Name => "missing-type-modifier";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var rows = image.Rows<TypeSpecificationRow>();
        for (var row = 1u; row <= rows.Count; row++)
        {
            ref var type = ref rows.GetRowRef(row);
            var content = image.ReadBlob(type.Signature);
            if (content is [(byte)ElementType.GenericInst, ..])
                type.Signature = image.AddBlob([0x20, 0x00, .. content]);
        }
    }
}
