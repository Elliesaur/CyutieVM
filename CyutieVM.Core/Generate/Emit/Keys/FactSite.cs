using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents one routine's reading of facts the runtime answers. They are mixed into one number kept for the run.
/// </summary>
internal abstract class FactSite : ImageSite
{
    public const int DrawnBytes = FormAt + ReadingForm.DrawnBytes;

    private const int FormAt = 2 * sizeof(ulong);

    protected FactSite(FieldDefinition known, ReadOnlySpan<byte> drawn)
    {
        Known = known;
        Number = BinaryPrimitives.ReadUInt64LittleEndian(drawn);
        Seed = BinaryPrimitives.ReadUInt64LittleEndian(drawn[8..]);
        Form = FormOf(drawn);
    }

    public sealed override FieldDefinition Known { get; init; }

    public override ulong Yields => Number;

    public sealed override ReadingForm Form { get; }

    /// <summary>Gets the number the site is built to yield.</summary>
    protected ulong Number { get; }

    protected ulong Seed { get; }

    public static ReadingForm FormOf(ReadOnlySpan<byte> drawn)
    {
        return new ReadingForm(drawn[FormAt..]);
    }

    protected override List<CilInstruction> Read(BodyEdit edit, CilLocalVariable number)
    {
        // The hash is turned into the number in place to leave neither in another local.
        var hash = number;
        List<CilInstruction> read =
        [
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Seed)),
            new CilInstruction(CilOpCodes.Stloc, hash)
        ];
        Gather(edit, read, hash);
        read.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        Correction(read);
        Form.Close(read);
        read.Add(new CilInstruction(CilOpCodes.Stloc, number));

        return read;
    }

    protected abstract void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash);

    /// <summary>Writes the instructions that push what turns the hash of the facts into the number.</summary>
    protected abstract void Correction(List<CilInstruction> il);

    /// <summary>Writes the instructions that mix the 64 bit value on the stack into the hash.</summary>
    protected void Mix(List<CilInstruction> il, CilLocalVariable hash)
    {
        Form.Hash.Write(il, hash, Known.DeclaringModule!.DefaultImporter);
    }

    /// <summary>Mixes a value into a hash exactly as the instructions of the site do.</summary>
    protected ulong Mix(ulong hash, ulong value)
    {
        return Form.Hash.Of(hash, value);
    }

    /// <summary>Returns what turns the hash of the facts into the number.</summary>
    protected ulong Close(ulong hash)
    {
        return Form.Correct(hash, Number);
    }
}
