using System.Buffers.Binary;
using System.Text;

namespace CyutieVM.Core.Vm.Blocks;

/// <summary>Serializes a compiled instruction stream to a flat byte array.</summary>
public static class Blob
{
    private static readonly int[] WholeProgramRegion = [0];

    /// <summary>Encodes <paramref name="code" /> and its entry index into a self-contained byte array.</summary>
    /// <param name="code">The compiled instruction stream.</param>
    /// <param name="entry">The entry instruction index.</param>
    /// <param name="regions">The first instruction index of each region. <c>null</c> means one region.</param>
    /// <param name="constants">The interned pool in handle order. It may be <c>null</c>.</param>
    /// <param name="buildSeed">The seed of the pool's mask. Zero writes the pool in the clear.</param>
    /// <param name="runs">The cells of each pool entry that is a run of array cells. It may be <c>null</c>.</param>
    /// <returns>The serialized byte array.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="code" /> is <c>null</c>.</exception>
    public static byte[] Serialize(
        Instruction[] code, int entry, IReadOnlyList<int>? regions = null,
        IReadOnlyList<string>? constants = null, ulong buildSeed = 0, IReadOnlyList<long[]?>? runs = null)
    {
#if VMGUARDS
            if (code is null) throw new ArgumentNullException(nameof(code));
#endif

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        var layout = BlobLayout.FromSeed(buildSeed);
        WriteHeader(writer, layout, entry, code.Length, false);
        foreach (var ins in code)
        {
            writer.Write((byte)ins.Op);
            writer.Write(ins.HasSrc);
            WriteOperand(writer, ins.Dst);
            if (ins.HasSrc) WriteOperand(writer, ins.Src);
        }

        WriteTail(writer, layout, regions, constants, buildSeed, runs);

        return stream.ToArray();
    }

    /// <summary>Encodes an encrypted program with its shape in the clear and its content as ciphertext.</summary>
    /// <param name="instructionCount">The number of instructions in the program.</param>
    /// <param name="entry">The entry instruction index.</param>
    /// <param name="regions">The first instruction index of each region in ascending order starting at zero.</param>
    /// <param name="encryptedBlocks">The encrypted bytes of each region in region order.</param>
    /// <param name="constants">The interned pool in handle order. It may be <c>null</c>.</param>
    /// <param name="buildSeed">The seed of the pool's mask. Zero writes the pool in the clear.</param>
    /// <param name="chained">
    ///     For each region whether it decodes under the key the previous region left. <c>null</c> means that every
    ///     region has its own key.
    /// </param>
    /// <param name="secretRegions">
    ///     The ascending indexes of the regions whose key a run binds. <c>null</c> means none.
    /// </param>
    /// <param name="renewable">
    ///     For each region whether it is stored under a fresh key once it is read. <c>null</c> means none.
    /// </param>
    /// <param name="secretRounds">The number of derivation rounds for the secret regions.</param>
    /// <param name="runs">The cells of each pool entry that is a run of array cells. It may be <c>null</c>.</param>
    /// <returns>The serialized byte array.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the two collections disagree on the region count.</exception>
    public static byte[] SerializeEncrypted(
        int instructionCount, int entry, IReadOnlyList<int> regions, IReadOnlyList<byte[]> encryptedBlocks,
        IReadOnlyList<string>? constants = null, ulong buildSeed = 0, bool[]? chained = null,
        IReadOnlyList<int>? secretRegions = null, int secretRounds = 0, bool[]? renewable = null,
        IReadOnlyList<long[]?>? runs = null)
    {
#if VMGUARDS
            if (regions is null) throw new ArgumentNullException(nameof(regions));
            if (encryptedBlocks is null) throw new ArgumentNullException(nameof(encryptedBlocks));
            if (regions.Count != encryptedBlocks.Count)
                throw new ArgumentException(
                    "Every region is one block and the two tables must have the same length.", nameof(encryptedBlocks));
#endif

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        var layout = BlobLayout.FromSeed(buildSeed);
        WriteHeader(writer, layout, entry, instructionCount, true);
        WriteChaining(writer, WriteRegions(writer, regions), chained);

        // These bits mark the regions that are stored under a fresh key after a read.
        WriteChaining(writer, regions.Count, renewable);

        // The regions with run derived keys are listed in key expansion order.
        writer.Write(secretRegions?.Count ?? 0);
        for (var i = 0; i < (secretRegions?.Count ?? 0); i++) writer.Write(secretRegions![i]);

        // The writer and the reader must use the same number of derivation rounds.
        writer.Write(secretRounds);

        writer.Write(encryptedBlocks.Count);
        foreach (var block in encryptedBlocks)
        {
            writer.Write(block.Length);
            writer.Write(block);
        }

        WriteConstants(writer, constants, buildSeed, runs);

        return stream.ToArray();
    }

    /// <summary>Writes the constant pool as a masked section in handle order.</summary>
    private static void WriteConstants(
        BinaryWriter writer, IReadOnlyList<string>? constants, ulong buildSeed, IReadOnlyList<long[]?>? runs)
    {
        var texts = constants ?? [];
        var encoded = new byte[texts.Count][];
        for (var i = 0; i < encoded.Length; i++)
            encoded[i] = runs is not null && i < runs.Count && runs[i] is { } cells
                ? EncodeRun(cells)
                : Encoding.UTF8.GetBytes(texts[i]);

        writer.Write(encoded.Length);
        foreach (var utf8 in encoded) writer.Write(utf8.Length);

        for (var i = 0; i < encoded.Length; i++)
            writer.Write(RollingBlockEncryption.MaskConstant(encoded[i], buildSeed, i));
    }

    /// <summary>Encodes array cells as a pool entry that starts with a mark no text begins with.</summary>
    private static byte[] EncodeRun(long[] cells)
    {
        var bytes = new byte[1 + cells.Length * sizeof(long)];
        bytes[0] = TextLayout.RunMark;
        for (var at = 0; at < cells.Length; at++)
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(1 + at * sizeof(long)), cells[at]);

        return bytes;
    }

    /// <summary>Encodes one block's instructions without an entry index or a count prefix.</summary>
    /// <param name="block">The block's instructions.</param>
    /// <returns>The encoded bytes.</returns>
    public static byte[] SerializeBlock(ReadOnlySpan<Instruction> block)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        writer.Write(block.Length);
        foreach (var ins in block)
        {
            writer.Write((byte)ins.Op);
            writer.Write(ins.HasSrc);
            WriteOperand(writer, ins.Dst);
            if (ins.HasSrc) WriteOperand(writer, ins.Src);
        }

        return stream.ToArray();
    }

    /// <summary>Writes the region table and returns the number of regions.</summary>
    private static int WriteRegions(BinaryWriter writer, IReadOnlyList<int>? regions)
    {
        var starts = regions is { Count: > 0 } ? regions : WholeProgramRegion;
        writer.Write(starts.Count);
        foreach (var start in starts)
            writer.Write(start);

        return starts.Count;
    }

    /// <summary>Writes one bit for each region that decodes under the previous region's key.</summary>
    private static void WriteChaining(BinaryWriter writer, int count, bool[]? chained)
    {
        var packed = new byte[(count + 7) / 8];
        for (var region = 0; region < count; region++)
            if (chained is not null && region < chained.Length && chained[region])
                packed[region / 8] |= (byte)(1 << (region % 8));

        writer.Write(packed);
    }

    /// <summary>
    ///     Writes one operand as kind, register or base, offset, indirect flag, immediate tag and raw bits.
    /// </summary>
    internal static void WriteOperand(BinaryWriter writer, Operand op)
    {
        writer.Write((byte)op.Kind);
        writer.Write(op.Register);
        writer.Write(op.Offset);
        writer.Write(op.IsIndirect);
        writer.Write((byte)op.Immediate.Tag);
        writer.Write(op.Immediate.RawBits());
    }

    /// <summary>Writes the header fields in this build's order.</summary>
    private static void WriteHeader(BinaryWriter writer, BlobLayout layout, int entry, int count, bool encrypted)
    {
        for (var position = 0; position < BlobLayout.HeaderFieldCount; position++)
            switch (layout.HeaderFieldAt(position))
            {
                case 0:
                    WriteInt(writer, layout, entry);
                    break;
                case 1:
                    WriteInt(writer, layout, count);
                    break;
                default:
                    writer.Write(encrypted);
                    break;
            }
    }

    /// <summary>Writes one integer in this build's byte order.</summary>
    internal static void WriteInt(BinaryWriter writer, BlobLayout layout, int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        if (layout.BigEndian) BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        else BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        writer.Write(bytes);
    }

    /// <summary>Writes the two trailing sections in this build's order.</summary>
    private static void WriteTail(
        BinaryWriter writer, BlobLayout layout, IReadOnlyList<int>? regions,
        IReadOnlyList<string>? constants, ulong buildSeed, IReadOnlyList<long[]?>? runs)
    {
        if (layout.ConstantsBeforeRegions)
        {
            WriteConstants(writer, constants, buildSeed, runs);
            WriteRegions(writer, regions);
            return;
        }

        WriteRegions(writer, regions);
        WriteConstants(writer, constants, buildSeed, runs);
    }
}
