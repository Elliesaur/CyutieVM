using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds attributes that share one large array. A reader decodes it once for each of them.</summary>
internal sealed class SharedAttributes : ImageTrick
{
    private const int Count = 5000;
    private const int Length = 200000;

    private static readonly byte[] Constructor = [0x20, 0x01, 0x01, 0x1D, 0x08];

    public override string Name => "shared-attributes";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var owner = image.Encode(CodedIndex.HasCustomAttribute, TableIndex.TypeDef, image.AddType());
        var method = image.Add(new MemberReferenceRow(
            image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeRef, image.AddMissingType()),
            image.AddString(".ctor"),
            image.AddBlob(Constructor)));

        // The value is a prolog, the length of the array, its items and the number of named arguments.
        var value = new byte[2 + sizeof(int) + Length * sizeof(int) + 2];
        value[0] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(value.AsSpan(2), Length);
        var row = new CustomAttributeRow(
            owner, image.Encode(CodedIndex.CustomAttributeType, TableIndex.MemberRef, method), image.AddBlob(value));
        for (var at = 0; at < Count; at++) image.Insert(row, other => other.Parent);
    }
}
