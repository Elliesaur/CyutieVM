using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Builder;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.IO;
using AsmResolver.PE.Builder;
using AsmResolver.PE.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AsmResolver.PE.File;
using CyutieVM.Core.Front.AntiDebug;

namespace CyutieVM.Core.Compile;

/// <summary>Represents the image of a module and its file.</summary>
internal sealed class BuiltImage
{
    private PEFile? _file;

    private BuiltImage(PEImageBuildResult result)
    {
        Result = result;
        Directory = result.ConstructedImage!.DotNetDirectory!;
        Metadata = Directory.Metadata!;
        Tables = Metadata.GetStream<TablesStream>();
    }

    public PEImageBuildResult Result { get; }

    public DotNetDirectory Directory { get; }

    public MetadataDirectory Metadata { get; }

    public TablesStream Tables { get; }

    /// <summary>Gets the file. Its addresses are final.</summary>
    public PEFile File => _file ?? throw new InvalidOperationException("The image is not laid out yet.");

    public (uint Start, uint End) Bodies => AntiDebugTable.Span(AntiDebugTable.Bodies(Tables));

    /// <summary>Gets where the metadata ends. It lies after the code.</summary>
    public uint MetadataEnd => Metadata.Rva + Metadata.GetPhysicalSize();

    private MetadataTable<FieldRvaRow> FieldData => Tables.GetTable<FieldRvaRow>(TableIndex.FieldRva);

    public static BuiltImage Build(ModuleDefinition module)
    {
        // The short header that a body without locals gets cannot ask for a zeroed stack.
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { InitializeLocals: true, LocalVariables.Count: 0 } body
                && body.Instructions.Any(instruction => instruction.OpCode.Code is CilCode.Localloc))
                body.LocalVariables.Add(new CilLocalVariable(module.CorLibTypeFactory.Int32));

        // The writer takes an empty resource for a copy of the first one when it looks for copies.
        var result = new ManagedPEImageBuilder(MetadataBuilderFlags.NoResourceDataDeduplication).CreateImage(module);

        return result is { HasFailed: false, ConstructedImage: not null }
            ? new BuiltImage(result)
            : throw new InvalidOperationException("The module image could not be built.");
    }

    public void LayOut()
    {
        _file = new ManagedPEFileBuilder().CreateFile(Result.ConstructedImage!);
        _file.UpdateHeaders();
    }

    /// <summary>Replaces bytes in the finished file.</summary>
    public void Patch(uint rva, byte[] bytes)
    {
        var section = FindSection(rva, rva + (uint)bytes.Length);
        section.Contents = section.Contents!.AsPatchedSegment().Patch(rva - section.Rva, bytes);
    }

    public uint RowOf(IMetadataMember member)
    {
        return Result.TokenMapping[member].Rid;
    }

    /// <summary>Returns the data of a field. Changes to it change the image.</summary>
    public byte[] DataOf(FieldDefinition field)
    {
        return Place(field).Data;
    }

    public (uint Rva, byte[] Data) Place(FieldDefinition field)
    {
        return AntiDebugTable.Data(FieldData, RowOf(field)) is { Segment: DataSegment data } found
            ? (found.Rva, data.Data)
            : throw new InvalidOperationException("The data of a field is missing from the image.");
    }

    public IEnumerable<(uint Start, uint End)> ListFieldData()
    {
        return AntiDebugTable.InitialData(FieldData);
    }

    public (byte[] Data, uint Rva) CodeOf(MethodDefinition method)
    {
        var row = Tables.GetTable<MethodDefinitionRow>(TableIndex.Method)[(int)RowOf(method) - 1];

        return row.Body?.GetSegment() is CilRawMethodBody { Code: DataSegment code }
            ? (code.Data, code.Rva)
            : throw new InvalidOperationException($"The code of {method.Name} is missing from the image.");
    }

    public byte[] SignatureOf(IMetadataMember member)
    {
        var token = Result.TokenMapping[member];
        var at = token.Table == TableIndex.Method
            ? Tables.GetTable<MethodDefinitionRow>(TableIndex.Method)[(int)token.Rid - 1].Signature
            : Tables.GetTable<FieldDefinitionRow>(TableIndex.Field)[(int)token.Rid - 1].Signature;

        return Metadata.GetStream<BlobStream>().GetBlobByIndex(at)
               ?? throw new InvalidOperationException("A signature a reading names is missing from the image.");
    }

    public PESection FindSection(uint start, uint end)
    {
        return File.TryGetSectionContainingRva(start, out var section) && section.ContainsRva(end - 1)
            ? section
            : throw new InvalidOperationException("Parts of the image that are read as one lie in different sections.");
    }

    public ReadOnlySpan<byte> Read(uint start, uint end)
    {
        var section = FindSection(start, end);
        using var held = new MemoryStream();
        section.Contents!.Write(new BinaryStreamWriter(held));

        return held.GetBuffer().AsSpan((int)(start - section.Rva), (int)(end - start));
    }
}
