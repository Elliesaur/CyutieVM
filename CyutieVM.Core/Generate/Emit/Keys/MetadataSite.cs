using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;
using AssemblyExtensions = System.Reflection.Metadata.AssemblyExtensions;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents one routine's reading of a part of the metadata at the address the runtime gives for it.
/// </summary>
internal sealed class MetadataSite : ImageSite
{
    /// <summary>The bytes of a record: the offset of the part, its length and the correction.</summary>
    public const int RecordBytes = 3 * sizeof(long);

    private const int LengthAt = sizeof(long);

    private const int CorrectionAt = 2 * sizeof(long);

    public required FieldDefinition Record { get; init; }

    public required override FieldDefinition Known { get; init; }

    public required SliceHash Hash { get; init; }

    public required ulong Number { get; init; }

    /// <summary>Gets the number left where the runtime gives no metadata.</summary>
    public required ulong Without { get; init; }

    /// <summary>Gets the share of the metadata this site reads relative to the other sites.</summary>
    public required int Weight { get; init; }

    /// <summary>Gets where this site comes in the order the parts are laid in.</summary>
    public required ulong Order { get; init; }

    public override ulong Yields => Number;

    public override ReadingForm Form => Hash.Form;

    protected override List<CilInstruction> Read(BodyEdit edit, CilLocalVariable number)
    {
        // The hash is turned into the number in place to leave neither in another local.
        var hash = number;
        var module = Record.DeclaringModule!;
        var importer = module.DefaultImporter;
        var corlib = module.CorLibTypeFactory;
        var at = edit.Fresh(StackWidth.Wide);
        var offset = edit.Fresh(StackWidth.Wide);
        var count = edit.Fresh(StackWidth.Wide);
        var cursor = edit.Fresh(StackWidth.Wide);
        var end = edit.Fresh(StackWidth.Wide);
        var size = edit.Fresh(StackWidth.Narrow);
        var blob = edit.Body.Declare(new CilLocalVariable(corlib.Byte.MakePointerType()));

        var without = new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Without));
        var done = new CilInstruction(CilOpCodes.Nop);
        var fits = new CilInstruction(CilOpCodes.Nop);
        var moves = new CilInstruction(CilOpCodes.Ldc_I8, 0L);
        var reads = importer.ImportMethod(typeof(Marshal).GetMethod(nameof(Marshal.ReadInt64), [typeof(nint)])!);

        List<CilInstruction> read =
        [
            new CilInstruction(CilOpCodes.Ldtoken, Record.DeclaringType!),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!)),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
                typeof(Type).GetProperty(nameof(Type.Assembly))!.GetMethod!)),
            new CilInstruction(CilOpCodes.Ldloca, blob),
            new CilInstruction(CilOpCodes.Ldloca, size),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(typeof(AssemblyExtensions).GetMethod(
                nameof(AssemblyExtensions.TryGetRawMetadata))!)),
            new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(without)),
            .. DataRecord.Address(Record),
            new CilInstruction(CilOpCodes.Stloc, at)
        ];

        ReadRecord(read, reads, at, 0);
        read.Add(new CilInstruction(CilOpCodes.Stloc, offset));
        ReadRecord(read, reads, at, LengthAt);
        read.Add(new CilInstruction(CilOpCodes.Stloc, count));

        // A part that does not lie inside what the runtime gave is replaced by its first word.
        read.AddRange(
        [
            new CilInstruction(CilOpCodes.Ldloc, count),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)sizeof(ulong)),
            new CilInstruction(CilOpCodes.Sub),
            new CilInstruction(CilOpCodes.Ldloc, size),
            new CilInstruction(CilOpCodes.Conv_I8),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)sizeof(ulong)),
            new CilInstruction(CilOpCodes.Sub),
            new CilInstruction(CilOpCodes.Bgt_Un, new CilInstructionLabel(moves)),
            new CilInstruction(CilOpCodes.Ldloc, offset),
            new CilInstruction(CilOpCodes.Ldloc, size),
            new CilInstruction(CilOpCodes.Conv_I8),
            new CilInstruction(CilOpCodes.Ldloc, count),
            new CilInstruction(CilOpCodes.Sub),
            new CilInstruction(CilOpCodes.Ble_Un, new CilInstructionLabel(fits)),
            moves,
            new CilInstruction(CilOpCodes.Stloc, offset),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)sizeof(ulong)),
            new CilInstruction(CilOpCodes.Stloc, count),
            fits,
            new CilInstruction(CilOpCodes.Ldloc, blob),
            new CilInstruction(CilOpCodes.Conv_U8),
            new CilInstruction(CilOpCodes.Ldloc, offset),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stloc, cursor),
            new CilInstruction(CilOpCodes.Ldloc, cursor),
            new CilInstruction(CilOpCodes.Ldloc, count),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stloc, end)
        ]);

        Hash.Write(read, importer, offset, cursor, end, hash,
        [
            new CilInstruction(CilOpCodes.Ldloc, cursor),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Call, reads)
        ]);
        ReadRecord(read, reads, at, CorrectionAt);
        Form.Close(read);
        read.Add(new CilInstruction(CilOpCodes.Stloc, number));
        read.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)));
        read.Add(without);
        read.Add(new CilInstruction(CilOpCodes.Stloc, number));
        read.Add(done);

        return read;
    }

    /// <summary>Writes the record of this site for a part of the metadata the build wrote.</summary>
    public void Fill(Span<byte> record, ReadOnlySpan<byte> part, int offset)
    {
        BinaryPrimitives.WriteInt64LittleEndian(record, offset);
        BinaryPrimitives.WriteInt64LittleEndian(record[LengthAt..], part.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(record[CorrectionAt..], Form.Correct(Hash.Of(part, offset), Number));
    }

    private static void ReadRecord(List<CilInstruction> il, IMethodDescriptor reads, CilLocalVariable at, int field)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)field));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Conv_I));
        il.Add(new CilInstruction(CilOpCodes.Call, reads));
    }
}
