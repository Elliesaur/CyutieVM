using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a field whose type is an array of arrays too deep to recurse through.</summary>
internal sealed class DeepArray : ImageTrick
{
    private const int Depth = 100000;

    public override string Name => "deep-array";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var signature = new byte[Depth + 2];
        signature.AsSpan().Fill(0x1D);
        signature[0] = 0x06;
        signature[^1] = 0x08;

        image.AddType();
        image.Add(new FieldDefinitionRow(
            FieldAttributes.Private | FieldAttributes.Static, image.AddName(), image.AddBlob(signature)));
    }
}
