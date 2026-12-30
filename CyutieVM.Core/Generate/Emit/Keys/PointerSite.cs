using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of the bytes at an address inside the image.</summary>
internal sealed class PointerSite : FactSite
{
    public PointerSite(FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
    }

    public override bool IsQuick => true;

    public required PointerRoute Route { get; init; }

    /// <summary>Gets the most bytes the site reads.</summary>
    public required int Length { get; init; }

    public required AssemblyReference Library { get; init; }

    /// <summary>Gets the field the image writer fills with the correction.</summary>
    public required FieldDefinition Record { get; init; }

    /// <summary>Gets the field whose data is a number known only from the final image.</summary>
    public required FieldDefinition Argument { get; init; }

    public IMetadataMember? Member { get; set; }

    public byte[]? Data { get; set; }

    public string? Text { get; set; }

    /// <summary>Gets or sets which of several rows of a table the site reads.</summary>
    public int Row { get; set; }

    public void Fill(ImageParts parts)
    {
        if (Route.Argument is { } argument)
            BinaryPrimitives.WriteInt64LittleEndian(parts.Data(Argument), argument(parts, this));

        var bytes = Route.Bytes(parts, this).Span;
        var hash = Seed;
        foreach (var one in bytes[..Math.Min(Length, bytes.Length)]) hash = Mix(hash, one);

        BinaryPrimitives.WriteUInt64LittleEndian(parts.Data(Record), Close(hash));
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        var code = new PointerCode(this, edit, il);
        Route.Locate(code);
        if (Route.InMetadata) code.StopAtMetadataEnd();

        var count = edit.Fresh(StackWidth.Narrow);
        var at = edit.Fresh(StackWidth.Narrow);
        var drawn = new CilInstruction(CilOpCodes.Ldc_I4, Length);
        var store = new CilInstruction(CilOpCodes.Stloc, count);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, code.Left));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)Length));
        il.Add(new CilInstruction(CilOpCodes.Bge, new CilInstructionLabel(drawn)));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, code.Left));
        il.Add(new CilInstruction(CilOpCodes.Conv_I4));
        il.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(store)));
        il.Add(drawn);
        il.Add(store);

        var test = new CilInstruction(CilOpCodes.Ldloc, at);
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        il.Add(new CilInstruction(CilOpCodes.Stloc, at));
        il.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(test)));
        var step = new CilInstruction(CilOpCodes.Ldloc, code.Start);
        il.Add(step);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Conv_I8));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Conv_I));
        il.Add(new CilInstruction(CilOpCodes.Ldind_U1));
        il.Add(new CilInstruction(CilOpCodes.Conv_U8));
        Mix(il, hash);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, at));
        il.Add(test);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, count));
        il.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(step)));
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }
}
