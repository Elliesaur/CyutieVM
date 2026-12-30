using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>One routine's reading of method bodies at a distance from an embedded resource.</summary>
internal sealed class ResourceSite : ImageSite
{
    /// <summary>The bytes of a record: the distance to the part, its length in words and the correction.</summary>
    public const int RecordBytes = 3 * sizeof(long);

    private const int RecordWords = RecordBytes / sizeof(long);

    public required string Resource { get; init; }

    /// <summary>Gets the offset of the record in the resource.</summary>
    public required int Record { get; init; }

    /// <summary>Gets a field whose data lies ahead of every method body in the image.</summary>
    public required FieldDefinition Floor { get; init; }

    public required override FieldDefinition Known { get; init; }

    public required SliceHash Hash { get; init; }

    public required ulong Number { get; init; }

    /// <summary>Gets the number left where the resource is not there to read from.</summary>
    public required ulong Without { get; init; }

    public required ulong DistanceKey { get; init; }

    public required ulong LengthKey { get; init; }

    public required int Weight { get; init; }

    public required ulong Order { get; init; }

    public override ulong Yields => Number;

    public override ReadingForm Form => Hash.Form;

    protected override List<CilInstruction> Read(BodyEdit edit, CilLocalVariable number)
    {
        // The hash goes straight into the number to leave no copy in another local.
        var hash = number;
        var module = Floor.DeclaringModule!;
        var importer = module.DefaultImporter;
        var corlib = module.CorLibTypeFactory;
        var at = edit.Fresh(StackWidth.Wide);
        var floor = edit.Fresh(StackWidth.Wide);
        var distance = edit.Fresh(StackWidth.Wide);
        var count = edit.Fresh(StackWidth.Wide);
        var start = edit.Fresh(StackWidth.Wide);
        var cursor = edit.Fresh(StackWidth.Wide);
        var end = edit.Fresh(StackWidth.Wide);
        var longs = corlib.Int64.MakeSzArrayType();
        var record = edit.Body.Declare(new CilLocalVariable(longs));
        var word = edit.Body.Declare(new CilLocalVariable(longs));
        var memory = importer.ImportTypeSignature(typeof(UnmanagedMemoryStream));
        var stream = edit.Body.Declare(new CilLocalVariable(memory));

        var copies = importer.ImportMethod(typeof(Marshal).GetMethod(
            nameof(Marshal.Copy), [typeof(nint), typeof(long[]), typeof(int), typeof(int)])!);
        var without = new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Without));
        var done = new CilInstruction(CilOpCodes.Nop);
        var fits = new CilInstruction(CilOpCodes.Nop);
        var moves = new CilInstruction(CilOpCodes.Ldloc, floor);

        List<CilInstruction> read =
        [
            new CilInstruction(CilOpCodes.Ldtoken, Floor.DeclaringType!),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!)),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
                typeof(Type).GetProperty(nameof(Type.Assembly))!.GetMethod!)),
            new CilInstruction(CilOpCodes.Ldstr, Resource),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(typeof(Assembly).GetMethod(
                nameof(Assembly.GetManifestResourceStream), [typeof(string)])!)),
            new CilInstruction(CilOpCodes.Isinst, memory.ToTypeDefOrRef()),
            new CilInstruction(CilOpCodes.Stloc, stream),
            new CilInstruction(CilOpCodes.Ldloc, stream),
            new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(without)),
            new CilInstruction(CilOpCodes.Ldloc, stream),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
                typeof(Stream).GetProperty(nameof(Stream.Length))!.GetMethod!)),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)(Record + RecordBytes)),
            new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(without)),
            new CilInstruction(CilOpCodes.Ldloc, stream),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(typeof(UnmanagedMemoryStream)
                .GetProperty(nameof(UnmanagedMemoryStream.PositionPointer))!.GetMethod!)),
            new CilInstruction(CilOpCodes.Conv_U8),
            new CilInstruction(CilOpCodes.Stloc, at),
            new CilInstruction(CilOpCodes.Ldc_I4, RecordWords),
            new CilInstruction(CilOpCodes.Newarr, corlib.Int64.ToTypeDefOrRef()),
            new CilInstruction(CilOpCodes.Stloc, record),
            new CilInstruction(CilOpCodes.Ldloc, at),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)Record),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldloc, record),
            new CilInstruction(CilOpCodes.Ldc_I4_0),
            new CilInstruction(CilOpCodes.Ldc_I4, RecordWords),
            new CilInstruction(CilOpCodes.Call, copies),
            new CilInstruction(CilOpCodes.Ldloc, record),
            new CilInstruction(CilOpCodes.Ldc_I4_0),
            new CilInstruction(CilOpCodes.Ldelem_I8),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)DistanceKey)),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Stloc, distance),
            new CilInstruction(CilOpCodes.Ldloc, record),
            new CilInstruction(CilOpCodes.Ldc_I4_1),
            new CilInstruction(CilOpCodes.Ldelem_I8),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)LengthKey)),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Stloc, count),
            .. DataRecord.Address(Floor),
            new CilInstruction(CilOpCodes.Stloc, floor),
            new CilInstruction(CilOpCodes.Ldloc, at),
            new CilInstruction(CilOpCodes.Ldloc, distance),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stloc, start),

            // A part is read only from between the floor and the resource. All of that range is mapped.
            new CilInstruction(CilOpCodes.Ldloc, start),
            new CilInstruction(CilOpCodes.Ldloc, floor),
            new CilInstruction(CilOpCodes.Blt_Un, new CilInstructionLabel(moves)),
            new CilInstruction(CilOpCodes.Ldloc, start),
            new CilInstruction(CilOpCodes.Ldloc, at),
            new CilInstruction(CilOpCodes.Bge_Un, new CilInstructionLabel(moves)),
            new CilInstruction(CilOpCodes.Ldloc, count),
            new CilInstruction(CilOpCodes.Ldc_I4_1),
            new CilInstruction(CilOpCodes.Conv_I8),
            new CilInstruction(CilOpCodes.Sub),
            new CilInstruction(CilOpCodes.Ldloc, at),
            new CilInstruction(CilOpCodes.Ldloc, start),
            new CilInstruction(CilOpCodes.Sub),
            new CilInstruction(CilOpCodes.Ldc_I4_3),
            new CilInstruction(CilOpCodes.Shr_Un),
            new CilInstruction(CilOpCodes.Blt_Un, new CilInstructionLabel(fits)),
            moves,
            new CilInstruction(CilOpCodes.Stloc, start),
            new CilInstruction(CilOpCodes.Ldc_I4_1),
            new CilInstruction(CilOpCodes.Conv_I8),
            new CilInstruction(CilOpCodes.Stloc, count),
            fits,
            new CilInstruction(CilOpCodes.Ldc_I4_1),
            new CilInstruction(CilOpCodes.Newarr, corlib.Int64.ToTypeDefOrRef()),
            new CilInstruction(CilOpCodes.Stloc, word),
            new CilInstruction(CilOpCodes.Ldloc, start),
            new CilInstruction(CilOpCodes.Stloc, cursor),
            new CilInstruction(CilOpCodes.Ldloc, start),
            new CilInstruction(CilOpCodes.Ldloc, count),
            new CilInstruction(CilOpCodes.Ldc_I4_3),
            new CilInstruction(CilOpCodes.Shl),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stloc, end)
        ];

        // Copying one word at a time keeps every allocation size constant.
        Hash.Write(read, importer, distance, cursor, end, hash,
        [
            new CilInstruction(CilOpCodes.Ldloc, cursor),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldloc, word),
            new CilInstruction(CilOpCodes.Ldc_I4_0),
            new CilInstruction(CilOpCodes.Ldc_I4_1),
            new CilInstruction(CilOpCodes.Call, copies),
            new CilInstruction(CilOpCodes.Ldloc, word),
            new CilInstruction(CilOpCodes.Ldc_I4_0),
            new CilInstruction(CilOpCodes.Ldelem_I8)
        ]);
        read.AddRange(
        [
            new CilInstruction(CilOpCodes.Ldloc, record),
            new CilInstruction(CilOpCodes.Ldc_I4_2),
            new CilInstruction(CilOpCodes.Ldelem_I8)
        ]);
        Form.Close(read);
        read.AddRange(
        [
            new CilInstruction(CilOpCodes.Stloc, number),
            new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)),
            without,
            new CilInstruction(CilOpCodes.Stloc, number),
            done
        ]);

        return read;
    }

    public void Fill(Span<byte> resource, uint resourceRva, ReadOnlySpan<byte> part, uint partRva)
    {
        var record = resource.Slice(Record, RecordBytes);
        var distance = (long)partRva - resourceRva;
        BinaryPrimitives.WriteUInt64LittleEndian(record, unchecked((ulong)distance) ^ DistanceKey);
        BinaryPrimitives.WriteUInt64LittleEndian(
            record[sizeof(long)..], (ulong)(part.Length / sizeof(ulong)) ^ LengthKey);
        BinaryPrimitives.WriteUInt64LittleEndian(
            record[(2 * sizeof(long))..], Form.Correct(Hash.Of(part, distance), Number));
    }
}
