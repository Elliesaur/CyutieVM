using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents a reading of a part of the assembly's code and metadata through the image or the file in one of
///     several ways.
/// </summary>
internal sealed class ImageWaySite : FactSite
{
    public ImageWaySite(FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
    }

    public required ImageWay Way { get; init; }

    public required MethodDefinition Reads { get; init; }

    /// <summary>Gets the field that states the offset of the range in the file.</summary>
    public required FieldDefinition Offset { get; init; }

    /// <summary>Gets the field that states the length of the range.</summary>
    public required FieldDefinition Count { get; init; }

    /// <summary>Gets the field that states the offset of the module version id in the file.</summary>
    public required FieldDefinition Identity { get; init; }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public required FieldDefinition Record { get; init; }

    /// <summary>Gets the field that states the digest a bundled copy has to have.</summary>
    public FieldDefinition? Bundled { get; init; }

    /// <summary>Gets the place of the image pointer in the module record of the targeted release.</summary>
    public required int Slot { get; init; }

    /// <summary>Returns the data of <see cref="Record" /> for the range the build wrote.</summary>
    public ulong Correct(ReadOnlySpan<byte> range, uint rva, ReadOnlySpan<byte> name)
    {
        var digest = Way switch
        {
            ImageWay.BundleProbe => Fold(name, Seed, Form.Hash),
            ImageWay.FieldRecord => Fold(range, Seed, Form.Hash) ^ ImageBytes.Placed(rva),
            _ => Fold(range, Seed, Form.Hash)
        };

        return Close(Mix(Seed, digest));
    }

    /// <summary>Returns the data of <see cref="Bundled" />.</summary>
    public ulong Expected(ReadOnlySpan<byte> range)
    {
        return Fold(range, Seed, Form.Hash);
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Offset));
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Count));
        il.Add(Bundled is null
            ? new CilInstruction(CilOpCodes.Ldsfld, Identity)
            : new CilInstruction(CilOpCodes.Ldsfld, Bundled));
        if (Way is ImageWay.FieldRecord or ImageWay.ModulePointer or ImageWay.AssemblyPointer)
            il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)Slot));

        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Seed)));
        if (Way is ImageWay.FieldRecord) il.Add(new CilInstruction(CilOpCodes.Ldtoken, Offset));

        il.Add(new CilInstruction(CilOpCodes.Call, Reads));
        Mix(il, hash);
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }

    // This must hash like the copy the site calls. It takes a word at a time and then the bytes that fill no whole
    // word.
    private static ulong Fold(ReadOnlySpan<byte> bytes, ulong seed, HashForm form)
    {
        var hash = seed;
        var at = 0;
        for (; at + sizeof(ulong) <= bytes.Length; at += sizeof(ulong))
            hash = form.Of(hash, BinaryPrimitives.ReadUInt64LittleEndian(bytes[at..]));

        for (; at < bytes.Length; at++) hash = form.Of(hash, bytes[at]);

        return hash;
    }
}
