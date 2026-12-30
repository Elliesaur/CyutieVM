using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Gives an unused type a field list that starts after the one of the next type.</summary>
internal sealed class ReversedFields : ImageTrick
{
    private static readonly byte[] Signature = [0x06, 0x08];

    public override string Name => "reversed-fields";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var first = (uint)image.Rows<FieldDefinitionRow>().Count + 1;
        var owners = new[] { image.AddType(), image.AddType(), image.AddType() };
        for (var at = 0; at < 2; at++)
            image.Add(new FieldDefinitionRow(
                FieldAttributes.Private | FieldAttributes.Static, image.AddName(), image.AddBlob(Signature)));

        image.Rows<TypeDefinitionRow>().GetRowRef(owners[1]).FieldList = first + 2;
    }
}
