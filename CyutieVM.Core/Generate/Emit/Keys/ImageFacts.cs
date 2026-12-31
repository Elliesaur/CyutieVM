using System.Buffers.Binary;
using System.Text;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Builder;
using AsmResolver.IO;
using AsmResolver.PE.File;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Compile.ParserTricks.Bodies;
using CyutieVM.Core.Front.AntiDebug;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Works out what the runtime will say about an image the build has laid out.</summary>
internal sealed class ImageFacts
{
    private const ulong StringTable = 0x70000000;

    private const int TinyStack = 8;

    private const int LongestSignature = 1024;

    private const int MostBytes = 0xFF;

    private const uint TablesHeader = 24;

    private readonly PEImageBuildResult _built;
    private readonly PEFile _file;
    private readonly MetadataDirectory _metadata;
    private readonly TablesStream _tables;
    private readonly StringsStream _names;
    private byte[]? _content;

    public ImageFacts(PEImageBuildResult built, PEFile file)
    {
        _built = built;
        _file = file;
        _metadata = built.ConstructedImage!.DotNetDirectory!.Metadata!;
        _tables = _metadata.GetStream<TablesStream>();
        _names = _metadata.GetStream<StringsStream>();
    }

    public int Token(IMetadataMember member)
    {
        return _built.TokenMapping[member].ToInt32();
    }

    public ulong StringToken(string text)
    {
        using var held = new MemoryStream();
        _metadata.GetStream<UserStringsStream>().Write(new BinaryStreamWriter(held));
        var at = held.ToArray().AsSpan().IndexOf(Encoding.Unicode.GetBytes(text));
        if (at < 0) throw new InvalidOperationException("A text a reading names is missing from the image.");

        // The length before the text takes one byte below 128 bytes and two above.
        return StringTable | (uint)(at - (text.Length * sizeof(char) + 1 < 0x80 ? 1 : 2));
    }

    /// <summary>Lays a field over the code of a method and returns where the field lies.</summary>
    public uint Overlay(FieldDefinition field, MethodDefinition method)
    {
        var code = (Row(method).Body?.GetSegment() as CilRawMethodBody)?.Code
                   ?? throw new InvalidOperationException($"The code of {method.Name} is missing from the image.");
        var rvas = _tables.GetTable<FieldRvaRow>(TableIndex.FieldRva);
        var rid = _built.TokenMapping[field].Rid;
        for (var at = 0; at < rvas.Count; at++)
            if (rvas[at] is { Data.IsBounded: true } row && row.Field == rid)
                rvas[at] = new FieldRvaRow(code.ToReference(), rid);

        return code.Rva;
    }

    /// <summary>
    ///     Returns the signature of a row as the file stores it. Returns <c>null</c> if the row has none or it is too
    ///     long to read as the program runs.
    /// </summary>
    public TrickValue? Signature(MetadataToken row)
    {
        var at = row.Table switch
        {
            TableIndex.Field => _tables.GetTable<FieldDefinitionRow>()[(int)row.Rid - 1].Signature,
            TableIndex.Method => _tables.GetTable<MethodDefinitionRow>()[(int)row.Rid - 1].Signature,
            TableIndex.MemberRef => _tables.GetTable<MemberReferenceRow>()[(int)row.Rid - 1].Signature,
            TableIndex.StandAloneSig => _tables.GetTable<StandAloneSignatureRow>()[(int)row.Rid - 1].Signature,
            _ => _tables.GetTable<TypeSpecificationRow>()[(int)row.Rid - 1].Signature
        };
        var blobs = _metadata.GetStream<BlobStream>();

        return at > 0 && at < blobs.GetPhysicalSize()
                      && blobs.GetBlobByIndex(at) is { Length: > 0 and <= LongestSignature } blob
            ? new TrickValue(row.ToInt32(), [.. blob.Select(one => (ulong)one)])
            : null;
    }

    /// <summary>Returns the code of a method and where its protected regions lie.</summary>
    public TrickValue? Code(uint row)
    {
        if (_tables.GetTable<MethodDefinitionRow>()[(int)row - 1].Body?.GetSegment() is not CilRawMethodBody
            { Code: DataSegment code } body)
            return null;

        List<ulong> numbers = [.. code.Data.Select(one => (ulong)one)];
        foreach (var section in (body as CilRawFatMethodBody)?.ExtraSections ?? [])
        {
            if (!section.IsEHTable || (section.Attributes & CilExtraSectionAttributes.OptILTable) != 0) continue;

            foreach (var at in ClauseShape.Places(section))
            {
                var region = section.Data.AsSpan(at, ClauseShape.SizeOf(section));
                numbers.Add(section.IsFat
                    ? BinaryPrimitives.ReadUInt32LittleEndian(region)
                    : BinaryPrimitives.ReadUInt16LittleEndian(region));
                numbers.Add(section.IsFat
                    ? BinaryPrimitives.ReadUInt32LittleEndian(region[4..])
                    : BinaryPrimitives.ReadUInt16LittleEndian(region[2..]));
                numbers.Add(section.IsFat ? BinaryPrimitives.ReadUInt32LittleEndian(region[8..]) : region[4]);
            }
        }

        return new TrickValue(new MetadataToken(TableIndex.Method, row).ToInt32(), numbers);
    }

    /// <summary>Returns the size the .NET header gives for itself.</summary>
    public TrickValue HeaderSize(uint size)
    {
        return Before(_built.ConstructedImage!.DotNetDirectory!.Rva, BitConverter.GetBytes(size));
    }

    /// <summary>Returns the bytes of a row and where they lie in the metadata.</summary>
    public TrickValue Row(MetadataToken row)
    {
        // The stream header has a row count for each table that has rows. The tables follow it in order.
        var at = _tables.Rva - _metadata.Rva + TablesHeader;
        var size = 0U;
        for (var index = TableIndex.Module; index <= TableIndex.GenericParamConstraint; index++)
        {
            var count = _tables.GetTableRowCount(index);
            if (count == 0) continue;

            at += sizeof(uint);
            var width = _tables.GetTable(index).Layout.RowSize;
            if (index < row.Table) at += count * width;
            else if (index == row.Table) (at, size) = (at + (row.Rid - 1) * width, width);
        }

        return Bytes(at, (int)size);
    }

    /// <summary>Returns the first bytes of a stream and where they lie in the metadata.</summary>
    public TrickValue Stream(IMetadataStream stream, int length)
    {
        return Bytes(stream.Rva - _metadata.Rva, length);
    }

    /// <summary>Returns the first bytes of a run in a heap and where they lie in the metadata.</summary>
    public TrickValue Heap<THeap>(uint at, int length)
        where THeap : class, IMetadataStream
    {
        return Bytes(_metadata.GetStream<THeap>().Rva - _metadata.Rva + at, length);
    }

    /// <summary>Returns the bytes of the metadata at a distance from its root.</summary>
    public TrickValue Bytes(uint at, int length)
    {
        length = Math.Min(length, MostBytes);
        _content ??= ReadMetadata();

        return new TrickValue(
            ((long)at << 8) | (uint)length,
            [.. _content.AsSpan((int)at, length).ToArray().Select(one => (ulong)one)]);
    }

    /// <summary>
    ///     Returns bytes that lie before the metadata in the same section by their distance from its root.
    /// </summary>
    public TrickValue Before(uint rva, byte[] content)
    {
        var distance = (long)rva - _metadata.Rva;

        return new TrickValue((distance << 8) | (uint)content.Length, [.. content.Select(one => (ulong)one)]);
    }

    public void Write(FieldDefinition field, ulong value)
    {
        var rvas = _tables.GetTable<FieldRvaRow>(TableIndex.FieldRva);
        if (AntiDebugTable.Data(rvas, _built.TokenMapping[field].Rid)?.Segment is not DataSegment data)
            throw new InvalidOperationException("The record of a runtime fact is missing from the image.");

        BinaryPrimitives.WriteUInt64LittleEndian(data.Data, value);
    }

    /// <summary>
    ///     Returns the fact one site reads the way <see cref="RuntimeFacts" /> does in the running module.
    /// </summary>
    public ulong Of(RuntimeFactSite site)
    {
        var (type, method, field, text) = site.About;
        var form = site.Form.Hash;
        switch (site.Fact)
        {
            case RuntimeFact.Data or RuntimeFact.Array:
                return Data(form, method, (int)field.FieldRva!.GetPhysicalSize());
            case RuntimeFact.Body:
                return Body(form, method);
            case RuntimeFact.String:
                return Mix(form, 0, text!);
            case RuntimeFact.Member:
                return Mix(form, 0, Name(Row(method).Name));
            case RuntimeFact.Identifier:
                return Mix(form, 0, _metadata.GetStream<GuidStream>()
                    .GetGuidByIndex(_tables.GetTable<ModuleDefinitionRow>(TableIndex.Module)[0].Mvid).ToString());
            case RuntimeFact.Attribute:
                return unchecked((ulong)(long)type.CustomAttributes[0].Signature!.FixedArguments[0].Element!);
            case RuntimeFact.Default:
                return BinaryPrimitives.ReadUInt64LittleEndian(method.ParameterDefinitions[0].Constant!.Value!.Data);
            case RuntimeFact.Import:
                var map = method.ImplementationMap!;

                return Mix(form, Mix(form, 0, map.Scope!.Name!), map.Name!);
            case RuntimeFact.Flags:
                var row = Row(method);

                return Mix(form, (ulong)row.Attributes, (ulong)row.ImplAttributes);
            case RuntimeFact.Layout:
                return Mix(form, type.ClassLayout!.ClassSize, (ulong)type.Fields[0].FieldOffset!.Value);
            case RuntimeFact.Order:
                return type.Fields.Aggregate(0UL, (hash, one) => Mix(form, hash, NameOf(one)));
            case RuntimeFact.Version:
                var assembly = _tables.GetTable<AssemblyDefinitionRow>(TableIndex.Assembly)[0];
                var version = new Version(
                    assembly.MajorVersion, assembly.MinorVersion, assembly.BuildNumber, assembly.RevisionNumber);

                // The runtime reads the text only up to its first zero but the image may have zeros after it.
                return Mix(
                    form,                     Mix(form, 0, version.ToString()), _metadata.VersionString.TrimEnd('\0'));
            case RuntimeFact.Resources:
                return _tables.GetTable<ManifestResourceRow>(TableIndex.ManifestResource)
                    .Aggregate(1UL, (hash, one) => Mix(form, hash, Name(one.Name)));
            default:
                throw new InvalidOperationException($"No image has the fact {site.Fact}.");
        }
    }

    private ulong Data(HashForm form, MethodDefinition method, int size)
    {
        var rva = ((CilRawMethodBody)Row(method).Body!.GetSegment()!).Code.Rva;
        if (!_file.TryGetSectionContainingRva(rva, out var section) || !section.ContainsRva(rva + (uint)size - 1))
            throw new InvalidOperationException("A field read by value lies outside the section of its routine.");

        using var held = new MemoryStream();
        section.Contents!.Write(new BinaryStreamWriter(held));
        var bytes = held.GetBuffer().AsSpan((int)(rva - section.Rva), size);
        var hash = 0UL;
        for (var at = 0; at < size; at += sizeof(ulong))
            hash = Mix(form, hash, BinaryPrimitives.ReadUInt64LittleEndian(bytes[at..]));

        return hash;
    }

    private ulong Body(HashForm form, MethodDefinition method)
    {
        var fat = Row(method).Body?.GetSegment() as CilRawFatMethodBody;

        return Mix(
            form,
            Mix(form, (ulong)(fat?.MaxStack ?? TinyStack), (ulong)(fat?.LocalVarSigToken.ToInt32() ?? 0)),
            (ulong)method.CilMethodBody!.ExceptionHandlers.Count);
    }

    private MethodDefinitionRow Row(MethodDefinition method)
    {
        return _tables.GetTable<MethodDefinitionRow>(TableIndex.Method)[(int)_built.TokenMapping[method].Rid - 1];
    }

    private string NameOf(FieldDefinition field)
    {
        return Name(
            _tables.GetTable<FieldDefinitionRow>(TableIndex.Field)[(int)_built.TokenMapping[field].Rid - 1].Name);
    }

    private static ulong Mix(HashForm form, ulong hash, ulong value)
    {
        return form.Of(hash, value);
    }

    private static ulong Mix(HashForm form, ulong hash, string text)
    {
        foreach (var one in text) hash = form.Of(hash, one);

        return form.Of(hash, (ulong)text.Length);
    }

    private string Name(uint at)
    {
        return _names.GetStringByIndex(at)!;
    }

    private byte[] ReadMetadata()
    {
        if (!_file.TryGetSectionContainingRva(_metadata.Rva, out var section))
            throw new InvalidOperationException("The metadata lies in no section of the image.");

        using var held = new MemoryStream();
        section.Contents!.Write(new BinaryStreamWriter(held));

        return held.GetBuffer().AsSpan((int)(_metadata.Rva - section.Rva), (int)_metadata.GetPhysicalSize()).ToArray();
    }
}
