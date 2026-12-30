using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents a table that gives a word of the image again by another route. A value is hidden under the word and
///     brought back with the table at a place that differs with the value. There is no one number to record.
/// </summary>
internal sealed class LiveTable
{
    public const int DrawnBytes = 3 * sizeof(ulong) + sizeof(uint) + HashForm.DrawnBytes;

    private const int LeastBits = 9;

    private const int BitChoices = 3;

    private const int WordBits = 64;

    private const int WordShift = 3;

    /// <summary>The bytes ahead of the words. They hold the distance to the part of the image.</summary>
    private const int DistanceBytes = sizeof(long);

    private readonly HashForm _form;
    private readonly ulong _seed;
    private readonly ulong _spread;
    private readonly ulong _place;
    private readonly int _bits;

    public LiveTable(IlTarget target, ReadOnlySpan<byte> drawn)
    {
        _seed = BinaryPrimitives.ReadUInt64LittleEndian(drawn);
        _spread = BinaryPrimitives.ReadUInt64LittleEndian(drawn[8..]) | 1UL;
        _place = BinaryPrimitives.ReadUInt64LittleEndian(drawn[16..]);
        var choices = BinaryPrimitives.ReadUInt32LittleEndian(drawn[24..]);
        _bits = LeastBits + (int)(choices % BitChoices);
        _form = new HashForm((int)((choices >> 9) % HashForm.Count), drawn[28..]);
        Field = DataRecord.Declare(target, DistanceBytes + (sizeof(ulong) << _bits));
    }

    public FieldDefinition Field { get; }

    /// <summary>
    ///     Gets where the part of the image the table gives again lies. It is set when the table is filled.
    /// </summary>
    public uint PartRva { get; private set; }

    private ReferenceImporter Importer => Field.DeclaringModule!.DefaultImporter;

    /// <summary>Lists the instructions that turn a value into a place of the table.</summary>
    public IEnumerable<CilInstruction> Place(CilLocalVariable value, CilLocalVariable place)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldloc, value),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)_spread)),
            new CilInstruction(CilOpCodes.Mul),
            new CilInstruction(CilOpCodes.Ldc_I4, WordBits - _bits),
            new CilInstruction(CilOpCodes.Shr_Un),
            new CilInstruction(CilOpCodes.Stloc, place)
        ];
    }

    /// <summary>Lists the instructions that push the word the image has for a place.</summary>
    public IEnumerable<CilInstruction> Word(CilLocalVariable place)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldsflda, Field),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldind_I8),
            new CilInstruction(CilOpCodes.Ldsflda, Field),
            new CilInstruction(CilOpCodes.Conv_U8),
            new CilInstruction(CilOpCodes.Add),
            .. At(place)
        ];
    }

    /// <summary>Lists the instructions that push the word found from an address the runtime handed out.</summary>
    public static IEnumerable<CilInstruction> Word(
        CilLocalVariable place, HeldNumber anchor, FieldDefinition distance)
    {
        return
        [
            .. anchor.Load(),
            new CilInstruction(CilOpCodes.Ldsfld, distance),
            new CilInstruction(CilOpCodes.Add),
            .. At(place)
        ];
    }

    /// <summary>Lists the instructions that push the same word out of the table.</summary>
    public IEnumerable<CilInstruction> Again(CilLocalVariable place, CilLocalVariable hash)
    {
        List<CilInstruction> il =
        [
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)_seed)),
            new CilInstruction(CilOpCodes.Stloc, hash),
            new CilInstruction(CilOpCodes.Ldloc, place)
        ];
        _form.Write(il, hash, Importer);
        il.Add(new CilInstruction(CilOpCodes.Ldsflda, Field));
        il.Add(new CilInstruction(CilOpCodes.Conv_U8));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)DistanceBytes));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.AddRange(At(place));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Xor));

        return il;
    }

    /// <summary>Fills the table for the image the build wrote.</summary>
    public void Fill(Span<byte> data, uint rva, ReadOnlySpan<byte> range, uint rangeRva)
    {
        var size = sizeof(ulong) << _bits;
        if (range.Length < size)
            throw new InvalidOperationException("The image is smaller than the part a live table gives again.");

        var start = (int)(_place % (ulong)(range.Length - size + 1));
        PartRva = rangeRva + (uint)start;
        BinaryPrimitives.WriteInt64LittleEndian(data, (long)PartRva - rva);
        for (var place = 0; place < 1 << _bits; place++)
        {
            var word = BinaryPrimitives.ReadUInt64LittleEndian(range[(start + place * sizeof(ulong))..]);
            BinaryPrimitives.WriteUInt64LittleEndian(
                data[(DistanceBytes + place * sizeof(ulong))..], word ^ _form.Of(_seed, (ulong)place));
        }
    }

    private static IEnumerable<CilInstruction> At(CilLocalVariable place)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldloc, place),
            new CilInstruction(CilOpCodes.Ldc_I4, WordShift),
            new CilInstruction(CilOpCodes.Shl),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldind_I8)
        ];
    }
}
