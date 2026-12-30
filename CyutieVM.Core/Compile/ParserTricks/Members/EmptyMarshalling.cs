using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a field whose marshalling description is empty.</summary>
internal sealed class EmptyMarshalling : ImageTrick
{
    /// <summary>The signature of a field that holds an <see cref="int" />.</summary>
    private static readonly byte[] Signature = [0x06, 0x08];

    public override string Name => "empty-marshalling";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        image.AddType();
        var field = image.Add(new FieldDefinitionRow(
            FieldAttributes.Private | FieldAttributes.Static, image.AddName(), image.AddBlob(Signature)));
        image.Insert(
            new FieldMarshalRow(image.Encode(CodedIndex.HasFieldMarshal, TableIndex.Field, field), image.AddBlob([])),
            row => row.Parent);
    }
}
