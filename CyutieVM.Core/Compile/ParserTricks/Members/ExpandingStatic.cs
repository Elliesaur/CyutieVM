using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Adds a generic struct with a static field of itself over itself. The runtime never finishes loading it and a
///     process that lists the types of the assembly dies.
/// </summary>
internal sealed class ExpandingStatic : ImageTrick
{
    public override string Name => "expanding-static";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var parent = image.Encode(
            CodedIndex.TypeDefOrRef, TableIndex.TypeRef, image.AddCoreType("System", nameof(ValueType)));
        var row = image.AddType(TypeAttributes.SequentialLayout | TypeAttributes.Sealed, extends: parent);
        image.InsertGenericParameters(image.Encode(CodedIndex.TypeOrMethodDef, TableIndex.TypeDef, row), 1);

        // The field type is the struct over the struct over its own type parameter.
        byte[] instance = [0x15, 0x11, .. image.EncodeType(TableIndex.TypeDef, row), 0x01];
        image.Add(new FieldDefinitionRow(
            FieldAttributes.Public | FieldAttributes.Static, image.AddName(),
            image.AddBlob([0x06, .. instance, .. instance, 0x13, 0x00])));
    }
}
