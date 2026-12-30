using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds fields named by the tails of one long name. A reader copies each one out in full.</summary>
internal sealed class SharedNames : ImageTrick
{
    private const int Count = 30000;
    private const int Length = 1000000;

    private static readonly byte[] Signature = [0x06, 0x08];

    public override string Name => "shared-names";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        image.AddType();
        var name = image.AddString(new string('b', Length));
        var signature = image.AddBlob(Signature);
        for (var at = 0u; at < Count; at++)
            image.Add(new FieldDefinitionRow(
                FieldAttributes.Private | FieldAttributes.Static, name + at, signature));
    }
}
