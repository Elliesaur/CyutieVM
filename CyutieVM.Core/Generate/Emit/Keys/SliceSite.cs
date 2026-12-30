using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     One routine's reading of a slice of the image. It yields the routine's number when the slice holds the bytes the
///     build wrote.
/// </summary>
internal sealed class SliceSite : ImageSite
{
    /// <summary>The bytes of a record: the distance to the slice, its length in words and the correction.</summary>
    public const int RecordBytes = 3 * sizeof(long);

    private const int LengthAt = sizeof(long);

    private const int CorrectionAt = 2 * sizeof(long);

    public required SliceTable Table { get; init; }

    /// <summary>Gets the offset of the record in its table.</summary>
    public required int Record { get; init; }

    public required SliceHash Hash { get; init; }

    /// <summary>Gets the field that keeps the masked number once the slice is read.</summary>
    public required override FieldDefinition Known { get; init; }

    /// <summary>Gets whether the site reads the table through a span instead of taking its address.</summary>
    public required bool BySpan { get; init; }

    public required ulong Number { get; init; }

    /// <summary>Gets the method that returns the first address past the image.</summary>
    public required MethodDefinition Limit { get; init; }

    /// <summary>Gets the site's reading of the whole image.</summary>
    public ImageFold? Whole { get; init; }

    /// <summary>Gets the number the site gives the reading of the whole image.</summary>
    public required ulong Given { get; init; }

    public override ulong Yields => Whole is { } whole ? unchecked(Number + whole.Of(Given)) : Number;

    public override ReadingForm Form => Hash.Form;

    /// <summary>Gets what the site subtracts from the distance in its record.</summary>
    public required int Offset { get; init; }

    public required int Weight { get; init; }

    public required ulong Order { get; init; }

    protected override List<CilInstruction> Read(BodyEdit edit, CilLocalVariable number)
    {
        // The hash goes straight into the number to leave no copy in another local.
        var hash = number;
        var table = edit.Fresh(StackWidth.Wide);
        var distance = edit.Fresh(StackWidth.Wide);
        var cursor = edit.Fresh(StackWidth.Wide);
        var end = edit.Fresh(StackWidth.Wide);

        List<CilInstruction> il =
        [
            .. Find(), new CilInstruction(CilOpCodes.Conv_U8), new CilInstruction(CilOpCodes.Stloc, table)
        ];

        ReadRecord(il, table, 0);
        il.Add(new CilInstruction(CilOpCodes.Stloc, distance));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, table));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, distance));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)-Offset));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        ReadRecord(il, table, LengthAt);
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_3));
        il.Add(new CilInstruction(CilOpCodes.Shl));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, end));

        il.AddRange(ImageLimit.Keep(Limit, table, cursor, end));
        Hash.Write(il, Table.Field.DeclaringModule!.DefaultImporter, distance, cursor, end, hash);
        ReadRecord(il, table, CorrectionAt);
        Form.Close(il);
        il.Add(new CilInstruction(CilOpCodes.Stloc, number));

        return il;
    }

    protected override void Finish(List<CilInstruction> il, HeldNumber number)
    {
        if (Whole is not { } whole) return;

        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Given)));
        il.Add(new CilInstruction(CilOpCodes.Call, whole.Read));
        il.AddRange(number.Load());
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.AddRange(number.Store());
    }

    public void Fill(Span<byte> table, uint tableRva, ReadOnlySpan<byte> slice, uint sliceRva)
    {
        var record = table.Slice(Record, RecordBytes);
        var distance = (long)sliceRva - tableRva + Offset;
        BinaryPrimitives.WriteInt64LittleEndian(record, distance);
        BinaryPrimitives.WriteInt64LittleEndian(record[LengthAt..], slice.Length / sizeof(ulong));
        BinaryPrimitives.WriteUInt64LittleEndian(
            record[CorrectionAt..], Form.Correct(Hash.Of(slice, distance), Number));
    }

    private IEnumerable<CilInstruction> Find()
    {
        if (!BySpan) return [new CilInstruction(CilOpCodes.Ldsflda, Table.Field)];

        var importer = Table.Field.DeclaringModule!.DefaultImporter;

        return
        [
            new CilInstruction(CilOpCodes.Ldtoken, Table.Field),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.CreateSpan))!.MakeGenericMethod(typeof(byte)))),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                typeof(MemoryMarshal).GetMethods()
                    .Single(method => method.Name == nameof(MemoryMarshal.GetReference)
                                      && method.GetParameters()[0].ParameterType.Name == typeof(ReadOnlySpan<>).Name)
                    .MakeGenericMethod(typeof(byte))))
        ];
    }

    private void ReadRecord(List<CilInstruction> il, CilLocalVariable table, int field)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldloc, table));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)(Record + field)));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Conv_I));
        il.Add(new CilInstruction(CilOpCodes.Ldind_I8));
    }
}
