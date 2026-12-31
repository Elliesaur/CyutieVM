using System.Buffers.Binary;
using System.Text;
using AsmResolver;
using AsmResolver.IO;
using AsmResolver.PE;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks;

/// <summary>Adds raw rows and heap entries to a built image without moving the ones it has.</summary>
internal sealed class ImageEditor
{
    /// <summary>The values of one kind that one trick offers at most.</summary>
    private const int OffersOfTrick = 3;

    private const int LargeHeap = 0x10000;
    private const uint MissingBlob = 0x1FFFFFF0;

    private static readonly Dictionary<Type, TableIndex> TableIndexes = new()
    {
        [typeof(ModuleDefinitionRow)] = TableIndex.Module,
        [typeof(TypeReferenceRow)] = TableIndex.TypeRef,
        [typeof(TypeDefinitionRow)] = TableIndex.TypeDef,
        [typeof(FieldDefinitionRow)] = TableIndex.Field,
        [typeof(MethodDefinitionRow)] = TableIndex.Method,
        [typeof(ParameterDefinitionRow)] = TableIndex.Param,
        [typeof(MemberReferenceRow)] = TableIndex.MemberRef,
        [typeof(StandAloneSignatureRow)] = TableIndex.StandAloneSig,
        [typeof(EventMapRow)] = TableIndex.EventMap,
        [typeof(EventDefinitionRow)] = TableIndex.Event,
        [typeof(PropertyMapRow)] = TableIndex.PropertyMap,
        [typeof(PropertyDefinitionRow)] = TableIndex.Property,
        [typeof(TypeSpecificationRow)] = TableIndex.TypeSpec,
        [typeof(AssemblyReferenceRow)] = TableIndex.AssemblyRef,
        [typeof(ExportedTypeRow)] = TableIndex.ExportedType
    };

    private readonly List<byte> _blobs;
    private readonly List<byte> _strings;
    private readonly int _programTypes;
    private readonly List<TrickOffer> _offers = [];
    private readonly List<Action<BuiltImage>> _afterLayout = [];
    private string _trick = string.Empty;
    private bool _wideBlobs;

    public ImageEditor(PEImage image, ulong seed, IEnumerable<uint> described)
    {
        Metadata = image.DotNetDirectory?.Metadata
                   ?? throw new InvalidOperationException("The image has no metadata for a parser trick to change.");
        Tables = Metadata.GetStream<TablesStream>();
        Random = new Random(unchecked((int)(seed ^ (seed >> 32))));
        _strings = Read<StringsStream>();
        _blobs = Read<BlobStream>();
        _programTypes = Rows<TypeDefinitionRow>().Count;
        if (_programTypes < 2)
            throw new InvalidOperationException("The image has no type for a parser trick to take a name shape from.");

        EngineTypes = FindEngineTypes();

        var methods = Rows<MethodDefinitionRow>();
        DescribedLocals = described
            .Select(row => methods[(int)row - 1].Body?.GetSegment())
            .OfType<CilRawFatMethodBody>()
            .Select(body => body.LocalVarSigToken.Rid)
            .ToHashSet();
    }

    public MetadataDirectory Metadata { get; }

    /// <summary>Maps the row of a method to the row of the decoy in front of it.</summary>
    public IReadOnlyDictionary<uint, uint> Twins { get; init; } = new Dictionary<uint, uint>();

    public IReadOnlySet<uint> Decoys { get; init; } = new HashSet<uint>();

    /// <summary>
    ///     Gets the rows of the types whose attributes the engine reads. One bad attribute hides the others.
    /// </summary>
    public IReadOnlySet<uint> Attributed { get; init; } = new HashSet<uint>();

    /// <summary>Maps each trick's name to the rows of the methods it noted in the module.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<uint>> Notes { get; init; }
        = new Dictionary<string, IReadOnlySet<uint>>();

    public IReadOnlySet<uint> Noted => Notes.GetValueOrDefault(_trick) ?? new HashSet<uint>();

    /// <summary>Gets the rows of the methods whose code the engine may ask the runtime for.</summary>
    public IReadOnlySet<uint> Shown { get; init; } = new HashSet<uint>();

    /// <summary>Gets what the engine can take out of the tricks as the program runs.</summary>
    public IReadOnlyList<TrickOffer> Offers => _offers;

    public TablesStream Tables { get; }

    /// <summary>Gets the rows of the types in the namespace of the build and of those nested in them.</summary>
    public IReadOnlyList<uint> EngineTypes { get; }

    /// <summary>
    ///     Gets the rows of the local signatures the runtime has to describe as the program runs. It checks those more
    ///     strictly than the ones of a method it only runs.
    /// </summary>
    public IReadOnlySet<uint> DescribedLocals { get; }

    /// <summary>Gets the source of every choice a trick makes. It is seeded by the build.</summary>
    public Random Random { get; }

    /// <summary>Adds a reference to a member of a type by its name and signature.</summary>
    public MetadataToken Refer(uint owner, uint name, uint signature)
    {
        var parent = Encode(CodedIndex.MemberRefParent, TableIndex.TypeDef, owner);

        return new MetadataToken(TableIndex.MemberRef, Add(new MemberReferenceRow(parent, name, signature)));
    }

    public IReadOnlyList<(uint Row, CilRawMethodBody Body, DataSegment Code)> ReadBodies()
    {
        List<(uint, CilRawMethodBody, DataSegment)> bodies = [];
        HashSet<CilRawMethodBody> seen = [];
        var row = 0U;
        foreach (var method in Rows<MethodDefinitionRow>())
        {
            row++;
            if (method.Body is not { IsBounded: true } reference
                || reference.GetSegment() is not CilRawMethodBody body || !seen.Add(body))
                continue;

            bodies.Add((row, body, body.Code as DataSegment
                                   ?? throw new InvalidOperationException(
                                       "A method body of the image cannot be changed.")));
        }

        return bodies;
    }

    /// <summary>Replaces tokens in the code of every method.</summary>
    public void Redirect(IReadOnlyDictionary<MetadataToken, MetadataToken> references)
    {
        // A replaced token keeps its length. The readings of the image are filled in after the tricks.
        foreach (var (_, _, code) in ReadBodies())
        {
            foreach (var instruction in new CilDisassembler(code.CreateReader()).ReadInstructions())
                if (instruction.Operand is MetadataToken token && references.TryGetValue(token, out var named))
                    BinaryPrimitives.WriteUInt32LittleEndian(
                        code.Data.AsSpan(instruction.Offset + instruction.OpCode.Size), named.ToUInt32());
        }
    }

    /// <summary>Sets the trick that later changes belong to.</summary>
    public void Start(string trick)
    {
        _trick = trick;
    }

    public void Offer(MetadataToken row)
    {
        Offer(OfferKind.Signatures, image => image.Signature(row));
    }

    /// <summary>Offers the engine what a static method the trick made returns for its own token.</summary>
    public void Offer(MetadataToken method, Func<long, long> result)
    {
        var token = method.ToInt32();
        Offer(OfferKind.Results, _ => new TrickValue(token, [unchecked((ulong)result(token))]));
    }

    /// <summary>Offers the engine the code of a method if the runtime is sure to describe it.</summary>
    public void OfferCode(uint row)
    {
        if (Shown.Contains(row)) Offer(OfferKind.Code, image => image.Code(row));
    }

    public void OfferBytes(Func<ImageFacts, TrickValue?> bytes)
    {
        Offer(OfferKind.Bytes, bytes);
    }

    /// <summary>Has something done to the image once every address in the file is settled.</summary>
    public void AfterLayout(Action<BuiltImage> change)
    {
        _afterLayout.Add(change);
    }

    public void Finish(BuiltImage image)
    {
        foreach (var change in _afterLayout) change(image);
    }

    public MetadataTable<TRow> Rows<TRow>()
        where TRow : struct, IMetadataRow
    {
        return Tables.GetTable<TRow>();
    }

    /// <summary>Gets the number of the first method of a type and the number past its last.</summary>
    public (uint First, uint End) MethodsOf(uint type)
    {
        var types = Rows<TypeDefinitionRow>();

        return (types[(int)type - 1].MethodList,
            type < types.Count ? types[(int)type].MethodList : (uint)Rows<MethodDefinitionRow>().Count + 1);
    }

    /// <summary>Gets the number of the first field of a type and the number past its last.</summary>
    public (uint First, uint End) FieldsOf(uint type)
    {
        var types = Rows<TypeDefinitionRow>();

        return (types[(int)type - 1].FieldList,
            type < types.Count ? types[(int)type].FieldList : (uint)Rows<FieldDefinitionRow>().Count + 1);
    }

    /// <summary>Appends a row and returns its one based number.</summary>
    public uint Add<TRow>(TRow row)
        where TRow : struct, IMetadataRow
    {
        var rows = Rows<TRow>();
        rows.Add(row);
        var number = (uint)rows.Count;
        if (row is FieldDefinitionRow or MethodDefinitionRow or MemberReferenceRow or StandAloneSignatureRow
            or TypeSpecificationRow)
            Offer(new MetadataToken(TableOf<TRow>(), number));

        // Only the rows of an unsorted table stay where they were added.
        if (row is ModuleDefinitionRow or TypeReferenceRow or TypeDefinitionRow or AssemblyReferenceRow
            or ExportedTypeRow or EventDefinitionRow or EventMapRow or PropertyDefinitionRow or PropertyMapRow
            or ParameterDefinitionRow)
            OfferBytes(image => image.Row(new MetadataToken(TableOf<TRow>(), number)));

        return number;
    }

    /// <summary>Inserts a row after the rows with the same key in a sorted table no token points into.</summary>
    public void Insert<TRow>(TRow row, Func<TRow, uint> key)
        where TRow : struct, IMetadataRow
    {
        var rows = Rows<TRow>();
        var at = rows.Count;
        while (at > 0 && key(rows[at - 1]) > key(row)) at--;

        rows.Insert(at, row);
    }

    public uint AddString(string text)
    {
        var at = (uint)_strings.Count;
        var content = Encoding.UTF8.GetBytes(text);
        _strings.AddRange(content);
        _strings.Add(0);
        OfferBytes(image => image.Heap<StringsStream>(at, content.Length));

        return at;
    }

    public uint AddBlob(ReadOnlySpan<byte> content)
    {
        var at = (uint)_blobs.Count;
        _blobs.AddRange(Compress(content.Length));
        _blobs.AddRange(content);
        var length = _blobs.Count - (int)at;
        OfferBytes(image => image.Heap<BlobStream>(at, length));

        return at;
    }

    /// <summary>Returns an offset that stays past the end of the blob heap however much is added later.</summary>
    public uint GetMissingBlob()
    {
        _wideBlobs = true;

        return MissingBlob;
    }

    /// <summary>Appends a blob whose stated length is shorter than its content.</summary>
    public uint AddShortBlob(ReadOnlySpan<byte> content, int length)
    {
        var at = (uint)_blobs.Count;
        _blobs.AddRange(Compress(length));
        _blobs.AddRange(content);

        return at;
    }

    public byte[] ReadBlob(uint offset)
    {
        var at = (int)offset;
        var (length, header) = _blobs[at] switch
        {
            < 0x80 => (_blobs[at], 1),
            < 0xC0 => (((_blobs[at] & 0x3F) << 8) | _blobs[at + 1], 2),
            _ => (((_blobs[at] & 0x1F) << 24) | (_blobs[at + 1] << 16) | (_blobs[at + 2] << 8) | _blobs[at + 3], 4)
        };

        return [.. _blobs.GetRange(at + header, length)];
    }

    public string ReadString(uint offset)
    {
        var at = (int)offset;

        return Encoding.UTF8.GetString([.. _strings.GetRange(at, _strings.IndexOf(0, at) - at)]);
    }

    /// <summary>Adds an unused abstract type named like the types of the program.</summary>
    public uint AddType(TypeAttributes attributes = 0, uint? ns = null, uint? extends = null)
    {
        return Add(new TypeDefinitionRow(
            attributes | TypeAttributes.Abstract,
            AddName(),
            ns ?? DrawType().Namespace,
            extends ?? Encode(CodedIndex.TypeDefOrRef, TableIndex.TypeRef, FindObject()),
            (uint)Rows<FieldDefinitionRow>().Count + 1,
            (uint)Rows<MethodDefinitionRow>().Count + 1));
    }

    /// <summary>Appends a new name shaped like a type name of the program.</summary>
    public uint AddName()
    {
        return AddString(NameShape.Draw(ReadString(DrawType().Name), Random));
    }

    /// <summary>Adds a type specification and returns its token as encoded in signatures.</summary>
    public byte[] AddTypeSpecification(ReadOnlySpan<byte> signature)
    {
        return EncodeType(TableIndex.TypeSpec, Add(new TypeSpecificationRow(AddBlob(signature))));
    }

    public byte[] EncodeType(TableIndex table, uint row)
    {
        return Compress((int)Encode(CodedIndex.TypeDefOrRef, table, row));
    }

    public void AddAttribute(uint parent, uint type, ReadOnlySpan<byte> constructor, ReadOnlySpan<byte> value)
    {
        var method = Add(new MemberReferenceRow(type, AddString(".ctor"), AddBlob(constructor)));
        Insert(
            new CustomAttributeRow(
                parent, Encode(CodedIndex.CustomAttributeType, TableIndex.MemberRef, method), AddBlob(value)),
            row => row.Parent);
    }

    /// <summary>Adds a reference to a type of an assembly that does not exist.</summary>
    public uint AddMissingType()
    {
        var assembly = Add(new AssemblyReferenceRow(1, 0, 0, 0, 0, 0, AddName(), 0, 0));

        return Add(new TypeReferenceRow(
            Encode(CodedIndex.ResolutionScope, TableIndex.AssemblyRef, assembly), AddName(), AddName()));
    }

    /// <summary>Adds a method with no body to the last type.</summary>
    public uint AddAbstractMethod(uint name, uint signature, uint? parameters = null)
    {
        return Add(new MethodDefinitionRow(
            SegmentReference.Null,
            0,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig
            | MethodAttributes.NewSlot | MethodAttributes.Abstract,
            name,
            signature,
            parameters ?? (uint)Rows<ParameterDefinitionRow>().Count + 1));
    }

    public int GetNextMethod()
    {
        return new MetadataToken(TableIndex.Method, (uint)Rows<MethodDefinitionRow>().Count + 1).ToInt32();
    }

    /// <summary>Adds a static method to the last type that takes and returns a <see cref="long" />.</summary>
    public uint AddStaticMethod(ISegmentReference body)
    {
        return Add(new MethodDefinitionRow(
            body,
            0,
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            AddName(),
            AddBlob([0x00, 0x01, 0x0A, 0x0A]),
            (uint)Rows<ParameterDefinitionRow>().Count + 1));
    }

    /// <summary>
    ///     Adds generic parameters to a type or method and returns the number of the first. Rows that point past them
    ///     are moved.
    /// </summary>
    public uint InsertGenericParameters(uint owner, int count)
    {
        var rows = Rows<GenericParameterRow>();
        var at = 0;
        while (at < rows.Count && rows[at].Owner <= owner) at++;

        var name = AddName();
        for (var index = 0; index < count; index++)
            rows.Insert(at + index, new GenericParameterRow((ushort)index, 0, owner, name));

        var constraints = Rows<GenericParameterConstraintRow>();
        for (var row = 1u; row <= constraints.Count; row++)
            if (constraints[(int)row - 1].Owner > at)
                constraints.GetRowRef(row).Owner += (uint)count;

        var attributes = Rows<CustomAttributeRow>();
        var encoder = Tables.GetIndexEncoder(CodedIndex.HasCustomAttribute);
        List<CustomAttributeRow> moved = [];
        foreach (var attribute in attributes)
        {
            var row = attribute;
            var parent = encoder.DecodeIndex(row.Parent);
            if (parent.Table == TableIndex.GenericParam && parent.Rid > at)
                row.Parent = Encode(
                    CodedIndex.HasCustomAttribute, TableIndex.GenericParam, parent.Rid + (uint)count);

            moved.Add(row);
        }

        // The runtime searches the attributes by parent and the moved rows must be sorted again.
        var next = 0;
        foreach (var row in moved.OrderBy(row => row.Parent)) attributes[next++] = row;

        return (uint)at + 1;
    }

    public uint AddCoreType(string ns, string name)
    {
        return Add(new TypeReferenceRow(
            Rows<TypeReferenceRow>()[(int)FindObject() - 1].ResolutionScope, AddString(name), AddString(ns)));
    }

    public uint FindCoreAssembly()
    {
        var scope = Rows<TypeReferenceRow>()[(int)FindObject() - 1].ResolutionScope;

        return Tables.GetIndexEncoder(CodedIndex.ResolutionScope).DecodeIndex(scope).Rid;
    }

    public uint Encode(CodedIndex kind, TableIndex table, uint row)
    {
        return Tables.GetIndexEncoder(kind).EncodeToken(new MetadataToken(table, row));
    }

    public void Save()
    {
        Replace<StringsStream>(name => new SerializedStringsStream(name, [.. _strings]));
        Replace<BlobStream>(name => new SerializedBlobStream(name, [.. _blobs]));
        Tables.StringIndexSize = _strings.Count < LargeHeap ? IndexSize.Short : IndexSize.Long;
        Tables.BlobIndexSize = _blobs.Count < LargeHeap && !_wideBlobs ? IndexSize.Short : IndexSize.Long;
    }

    /// <summary>Writes a length in the compressed form signatures and blobs use.</summary>
    public static byte[] Compress(int value)
    {
        return value switch
        {
            < 0x80 => [(byte)value],
            < 0x4000 => [(byte)(0x80 | (value >> 8)), (byte)value],
            _ => [(byte)(0xC0 | (value >> 24)), (byte)(value >> 16), (byte)(value >> 8), (byte)value]
        };
    }

    /// <summary>Reads a compressed number at a place in a signature and moves past it.</summary>
    public static int Decompress(ReadOnlySpan<byte> content, ref int at)
    {
        int first = content[at++];
        if (first < 0x80) return first;
        if (first < 0xC0) return ((first & 0x3F) << 8) | content[at++];

        return ((first & 0x1F) << 24) | (content[at++] << 16) | (content[at++] << 8) | content[at++];
    }

    private void Offer(OfferKind kind, Func<ImageFacts, TrickValue?> resolve)
    {
        if (_offers.Count(offer => offer.Trick == _trick && offer.Kind == kind) < OffersOfTrick)
            _offers.Add(new TrickOffer(_trick, kind, resolve));
    }

    private static TableIndex TableOf<TRow>()
    {
        return TableIndexes[typeof(TRow)];
    }

    private uint FindObject()
    {
        var strings = Metadata.GetStream<StringsStream>();
        var rows = Rows<TypeReferenceRow>();
        for (var at = 0; at < rows.Count; at++)
            if (strings.GetStringByIndex(rows[at].Name) == "Object"
                && strings.GetStringByIndex(rows[at].Namespace) == "System")
                return (uint)at + 1;

        throw new InvalidOperationException("The image names no System.Object for a parser trick to derive from.");
    }

    // This has to run before the tricks. One of them nests a type in itself.
    private List<uint> FindEngineTypes()
    {
        var types = Rows<TypeDefinitionRow>();
        var enclosing = Rows<NestedClassRow>().ToDictionary(row => row.NestedClass, row => row.EnclosingClass);
        List<uint> found = [];
        for (var type = 1u; type <= types.Count; type++)
        {
            var outer = type;
            while (enclosing.TryGetValue(outer, out var next)) outer = next;

            if (ReadString(types[(int)outer - 1].Namespace) == RuntimeRenamer.Marker) found.Add(type);
        }

        return found;
    }

    private TypeDefinitionRow DrawType()
    {
        // The first type is skipped because the global type has the same name in every module.
        return Rows<TypeDefinitionRow>()[Random.Next(1, _programTypes)];
    }

    private List<byte> Read<TStream>()
        where TStream : class, IMetadataStream
    {
        if (!Metadata.TryGetStream<TStream>(out var stream)) return [0];

        using var held = new MemoryStream();
        stream.Write(new BinaryStreamWriter(held));

        return [.. held.ToArray()];
    }

    private void Replace<TStream>(Func<string, TStream> create)
        where TStream : class, IMetadataStream
    {
        if (!Metadata.TryGetStream<TStream>(out var stream)) return;

        Metadata.Streams[Metadata.Streams.IndexOf(stream)] = create(stream.Name);
    }
}
