using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents one routine's reading of how much code the runtime compiled for a method nothing calls.
/// </summary>
internal sealed class CompiledSite : FactSite
{
    private readonly FieldDefinition _size;

    public CompiledSite(
        MethodDefinition measured, FieldDefinition size, FieldDefinition record,
        FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        Measured = measured;
        _size = size;
        Record = record;
    }

    public MethodDefinition Measured { get; }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public FieldDefinition Record { get; }

    /// <summary>Returns the data of <see cref="Record" /> for the length of the code the build wrote.</summary>
    public ulong Correct(int length)
    {
        return Close(Mix(Seed, (ulong)length));
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, _size));
        Mix(il, hash);
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }
}
