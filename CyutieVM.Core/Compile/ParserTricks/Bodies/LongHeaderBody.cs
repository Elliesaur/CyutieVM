using AsmResolver;
using AsmResolver.IO;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Represents a method body whose header says it is longer than usual and has other code in the rest.
/// </summary>
internal sealed class LongHeaderBody : CilRawFatMethodBody
{
    private const int UsualWords = 3;

    /// <summary>The words the four bits that state the length of a header can add to it.</summary>
    private const int MostWords = 15 - UsualWords;

    private const int LengthShift = 12;

    private readonly byte[] _rest;

    public LongHeaderBody(CilRawMethodBody body, ushort maxStack, ReadOnlySpan<byte> rest)
        : base(
            (body as CilRawFatMethodBody)?.Attributes ?? CilMethodBodyAttributes.Fat,
            (body as CilRawFatMethodBody)?.MaxStack ?? maxStack,
            (body as CilRawFatMethodBody)?.LocalVarSigToken ?? 0U,
            body.Code)
    {
        foreach (var section in (body as CilRawFatMethodBody)?.ExtraSections ?? []) ExtraSections.Add(section);

        _rest = new byte[((uint)rest.Length).Align(sizeof(uint))];
        rest.CopyTo(_rest);
        if (_rest.Length > MostWords * sizeof(uint))
            throw new ArgumentException("The code does not fit into the header of a method.", nameof(rest));
    }

    public override void UpdateOffsets(in RelocationParameters parameters)
    {
        // The parts after the header are laid out past the extra code. The body keeps its own offset.
        base.UpdateOffsets(parameters.WithAdvance((uint)_rest.Length));
        Offset -= (uint)_rest.Length;
        Rva -= (uint)_rest.Length;
    }

    public override uint GetPhysicalSize()
    {
        return base.GetPhysicalSize() + (uint)_rest.Length;
    }

    public byte[] GetHeader()
    {
        using var held = new MemoryStream();
        WriteHeader(new BinaryStreamWriter(held));

        return held.ToArray();
    }

    public override void Write(BinaryStreamWriter writer)
    {
        WriteHeader(writer);
        Code.Write(writer);
        if (!HasSections) return;

        writer.Align(sizeof(uint));
        foreach (var section in ExtraSections) section.Write(writer);
    }

    private void WriteHeader(BinaryStreamWriter writer)
    {
        var words = UsualWords + _rest.Length / sizeof(uint);
        writer.WriteUInt16((ushort)((int)Attributes | (words << LengthShift)));
        writer.WriteUInt16(MaxStack);
        writer.WriteUInt32(Code.GetPhysicalSize());
        writer.WriteUInt32(LocalVarSigToken.ToUInt32());
        writer.WriteBytes(_rest);
    }
}
