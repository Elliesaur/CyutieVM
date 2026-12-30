using System.Runtime.InteropServices;
using System.Text;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Builder;
using AsmResolver.IO;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.AntiDebug;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the parts of a built image that a pointer may land in.</summary>
internal sealed class ImageParts
{
    private readonly PEImageBuildResult _built;

    public ImageParts(PEImageBuildResult built)
    {
        _built = built;
        var metadata = built.ConstructedImage!.DotNetDirectory!.Metadata!;
        Tables = metadata.GetStream<TablesStream>();
        Metadata = Bytes(metadata);
        Strings = Find(metadata.GetStream<StringsStream>());
        Blobs = Find(metadata.GetStream<BlobStream>());
        UserStrings = metadata.TryGetStream(out UserStringsStream? texts) ? Find(texts) : -1;
    }

    public TablesStream Tables { get; }

    public byte[] Metadata { get; }

    /// <summary>Gets where the string heap starts in the metadata.</summary>
    public int Strings { get; }

    /// <summary>Gets where the blob heap starts in the metadata.</summary>
    public int Blobs { get; }

    /// <summary>Gets where the user string heap starts in the metadata. -1 means there is none.</summary>
    public int UserStrings { get; }

    public uint MetadataRva => _built.ConstructedImage!.DotNetDirectory!.Metadata!.Rva;

    /// <summary>Returns where a run of <see cref="Metadata" /> lies in the image.</summary>
    public uint RvaOf(ReadOnlyMemory<byte> run)
    {
        return MemoryMarshal.TryGetArray(run, out var held) && held.Array == Metadata
            ? MetadataRva + (uint)held.Offset
            : throw new InvalidOperationException("These bytes are no part of the metadata.");
    }

    /// <summary>Returns where the data of an embedded resource lies in the image just after its length.</summary>
    public uint DataRva(ManifestResource resource)
    {
        var row = Tables.GetTable<ManifestResourceRow>()[(int)Token(resource).Rid - 1];

        return _built.ConstructedImage!.DotNetDirectory!.DotNetResources!.Rva + row.Offset + sizeof(int);
    }

    public MetadataToken Token(IMetadataMember member)
    {
        return _built.TokenMapping[member];
    }

    /// <summary>Returns the metadata from a name of the string heap on.</summary>
    public ReadOnlyMemory<byte> Name(uint offset)
    {
        return Metadata.AsMemory(Strings + (int)offset);
    }

    /// <summary>Returns the metadata from the first byte of the content of a blob on.</summary>
    public ReadOnlyMemory<byte> Blob(uint offset)
    {
        var at = Blobs + (int)offset;
        var prefix = Metadata[at] switch
        {
            < 0x80 => 1,
            < 0xC0 => 2,
            _ => 4
        };

        return Metadata.AsMemory(at + prefix);
    }

    /// <summary>Returns the metadata from the first character of a user string on.</summary>
    public ReadOnlyMemory<byte> UserString(string text)
    {
        return Metadata.AsMemory(UserStrings + UserStringAt(text));
    }

    public int UserStringToken(string text)
    {
        // A string this short has a length of one byte ahead of its characters.
        return 0x70000000 | (UserStringAt(text) - 1);
    }

    public (MemberReferenceRow Row, int Token) Reference(int chosen)
    {
        var rows = Tables.GetTable<MemberReferenceRow>();
        var at = chosen % rows.Count;

        return (rows[at], 0x0A000000 | (at + 1));
    }

    /// <summary>Returns a custom attribute chosen by a number from those that have a value.</summary>
    public (CustomAttributeRow Row, int Token) Attribute(int chosen)
    {
        var rows = Tables.GetTable<CustomAttributeRow>();
        var held = new List<int>();
        for (var at = 0; at < rows.Count; at++)
            if (rows[at].Value > 0 && Blobs + rows[at].Value < Metadata.Length)
                held.Add(at);

        var row = held[chosen % held.Count];

        return (rows[row], 0x0C000000 | (row + 1));
    }

    public ConstantRow Constant(IMetadataMember field)
    {
        var parent = Tables.GetIndexEncoder(CodedIndex.HasConstant).EncodeToken(Token(field));

        return Tables.GetTable<ConstantRow>().First(row => row.Parent == parent);
    }

    public ImplementationMapRow Import(IMetadataMember method)
    {
        var member = Tables.GetIndexEncoder(CodedIndex.MemberForwarded).EncodeToken(Token(method));

        return Tables.GetTable<ImplementationMapRow>().First(row => row.MemberForwarded == member);
    }

    public byte[] Data(FieldDefinition field)
    {
        return AntiDebugTable.Data(Tables.GetTable<FieldRvaRow>(TableIndex.FieldRva), Token(field).Rid)?.Segment
            is DataSegment data
            ? data.Data
            : throw new InvalidOperationException("The data a reading names is missing from the image.");
    }

    private int UserStringAt(string text)
    {
        var at = Metadata.AsSpan(UserStrings).IndexOf(Encoding.Unicode.GetBytes(text));

        return at > 0 ? at : throw new InvalidOperationException("A string a reading names is missing from the image.");
    }

    private static byte[] Bytes(IWritable part)
    {
        using var stream = new MemoryStream();
        part.Write(new BinaryStreamWriter(stream));

        return stream.ToArray();
    }

    private int Find(IWritable heap)
    {
        var at = Metadata.AsSpan().IndexOf(Bytes(heap));

        return at >= 0 ? at : throw new InvalidOperationException("A heap of the image is not in its metadata.");
    }
}
