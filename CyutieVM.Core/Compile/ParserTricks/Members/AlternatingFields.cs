using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds types whose field lists alternate. Every second type has every field.</summary>
internal sealed class AlternatingFields : ImageTrick
{
    private const int Types = 8000;
    private const int Fields = 60000;

    /// <summary>The signature of a field that holds an <see cref="int" />.</summary>
    private static readonly byte[] Signature = [0x06, 0x08];

    public override string Name => "alternating-fields";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var first = (uint)image.Rows<FieldDefinitionRow>().Count + 1;
        var owners = Enumerable.Range(0, Types).Select(_ => image.AddType()).ToList();
        var field = new FieldDefinitionRow(
            FieldAttributes.Private | FieldAttributes.Static, image.AddName(), image.AddBlob(Signature));
        for (var at = 0; at < Fields; at++) image.Add(field);

        for (var at = 1; at < Types; at += 2)
            image.Rows<TypeDefinitionRow>().GetRowRef(owners[at]).FieldList = first + Fields;
    }
}
