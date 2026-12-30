using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Computes the hash of one site's slice at build time and writes the instructions for it.</summary>
internal sealed class SliceHash
{
    public const int KeyBytes = FormAt + ReadingForm.DrawnBytes;

    private const int FormAt = 3 * sizeof(ulong);

    private const int Ending = 32;

    private readonly ulong _seed;
    private readonly ulong _spread;
    private readonly ulong _closing;

    public SliceHash(ReadOnlySpan<byte> key)
    {
        if (key.Length < KeyBytes)
            throw new ArgumentException("The key is too short to draw a hash from.", nameof(key));

        _seed = BinaryPrimitives.ReadUInt64LittleEndian(key);

        // Odd multipliers make every step a bijection of the hash.
        _spread = BinaryPrimitives.ReadUInt64LittleEndian(key[8..]) | 1UL;
        _closing = BinaryPrimitives.ReadUInt64LittleEndian(key[16..]) | 1UL;
        Form = new ReadingForm(key[FormAt..]);
    }

    public ReadingForm Form { get; }

    public ulong Of(ReadOnlySpan<byte> slice, long distance)
    {
        var hash = unchecked((ulong)distance * _spread + _seed);
        for (var at = 0; at < slice.Length; at += sizeof(ulong))
            hash = Form.Hash.Of(hash, BinaryPrimitives.ReadUInt64LittleEndian(slice[at..]));

        hash = unchecked(hash * _closing);

        return hash ^ (hash >> Ending);
    }

    /// <summary>Writes the instructions that hash the slice and leave the result on the stack.</summary>
    public void Write(
        List<CilInstruction> il, ReferenceImporter importer, CilLocalVariable distance, CilLocalVariable cursor,
        CilLocalVariable end, CilLocalVariable hash, IReadOnlyList<CilInstruction>? load = null)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldloc, distance));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)_spread)));
        il.Add(new CilInstruction(CilOpCodes.Mul));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)_seed)));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));

        load ??=
        [
            new CilInstruction(CilOpCodes.Ldloc, cursor),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldind_I8)
        ];
        il.AddRange(load);
        Form.Hash.Write(il, hash, importer);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)sizeof(ulong)));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, end));
        il.Add(new CilInstruction(CilOpCodes.Blt_Un, new CilInstructionLabel(load[0])));

        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)_closing)));
        il.Add(new CilInstruction(CilOpCodes.Mul));
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4, Ending));
        il.Add(new CilInstruction(CilOpCodes.Shr_Un));
        il.Add(new CilInstruction(CilOpCodes.Xor));
    }
}
