using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of the IL offset the runtime reports for a statement of a routine.</summary>
internal sealed class PositionSite : FactSite
{
    public PositionSite(FieldDefinition record, FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        Record = record;
    }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public FieldDefinition Record { get; }

    public required MethodDefinition Routine { get; init; }

    /// <summary>Gets the first instruction of the statement the offset is of.</summary>
    public required CilInstruction Measured { get; init; }

    public ulong Correct()
    {
        var body = Routine.CilMethodBody!;
        if (!body.Instructions.Contains(Measured))
            throw new InvalidOperationException("The statement a position reading measures left its body.");

        body.Instructions.CalculateOffsets();

        return Close(Mix(Seed, (ulong)Measured.Offset));
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        il.Add(new CilInstruction(CilOpCodes.Call, Routine));
        il.Add(new CilInstruction(CilOpCodes.Conv_I8));
        Mix(il, hash);
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }
}
