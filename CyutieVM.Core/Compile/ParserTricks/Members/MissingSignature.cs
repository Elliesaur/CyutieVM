using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a property with no accessors whose signature lies past the end of the blob heap.</summary>
internal sealed class MissingSignature : ImageTrick
{
    public override string Name => "missing-signature";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var owner = image.AddType();
        image.Insert(
            new PropertyMapRow(owner, (uint)image.Rows<PropertyDefinitionRow>().Count + 1), row => row.Parent);
        image.Add(new PropertyDefinitionRow(0, image.AddName(), image.GetMissingBlob()));
    }
}
