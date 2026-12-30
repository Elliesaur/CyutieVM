using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>One of the forms a way of reading is written in.</summary>
internal sealed class ReadingForm
{
    /// <summary>The bytes of key material one form draws.</summary>
    public const int DrawnBytes = sizeof(uint) + KeepForm.DrawnBytes + HashForm.DrawnBytes;

    private static readonly CilOpCode[] Closings = [CilOpCodes.Xor, CilOpCodes.Add, CilOpCodes.Sub];

    private readonly CilOpCode _closes;

    public ReadingForm(ReadOnlySpan<byte> drawn)
        : this((int)(BinaryPrimitives.ReadUInt32LittleEndian(drawn) % (uint)Count), drawn[sizeof(uint)..])
    {
    }

    public ReadingForm(int index, ReadOnlySpan<byte> drawn)
    {
        var calls = Enum.GetValues<CallForm>();
        Calls = calls[index % calls.Length];
        index /= calls.Length;
        _closes = Closings[index % Closings.Length];
        index /= Closings.Length;
        Keeps = new KeepForm(index % KeepForm.Count, drawn);
        Hash = new HashForm(index / KeepForm.Count, drawn[KeepForm.DrawnBytes..]);
    }

    public static int Count =>
        Enum.GetValues<CallForm>().Length * Closings.Length * KeepForm.Count * HashForm.Count;

    public HashForm Hash { get; }

    public KeepForm Keeps { get; }

    public CallForm Calls { get; }

    /// <summary>Returns the correction that turns a hash into a number.</summary>
    public ulong Correct(ulong hash, ulong number)
    {
        return unchecked(_closes.Code switch
        {
            CilCode.Add => number - hash,
            CilCode.Sub => hash - number,
            _ => hash ^ number
        });
    }

    /// <summary>Writes the instruction that turns the hash and the correction on the stack into the number.</summary>
    public void Close(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(_closes));
    }
}
