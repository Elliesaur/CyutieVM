using System.Buffers.Binary;
using System.Text;
using CyutieVM.Core.Vm.Dispatch;

namespace CyutieVM.Core.Vm.Blocks;

/// <summary>Reads a serialized program's container and decodes its instructions into the lanes a shape runs.</summary>
public static class BlobLoader
{
    private const int OperandBytes = 16;

    private const int MinimumInstructionBytes = 2 + OperandBytes;

    /// <summary>The offset of a block's first instruction after the leading count.</summary>
    internal const int FirstInstruction = 4;

    /// <summary>Decodes a container into the lanes a shape reads.</summary>
    /// <param name="blob">The serialized byte array.</param>
    /// <param name="buildSeed">The seed of the constant pool's mask. Zero reads the pool in the clear.</param>
    /// <param name="map">The build's dispatch schedule. It is <c>null</c> when opcodes are in the clear.</param>
    /// <param name="lanes">
    ///     The layout the consumer expects. Pass <c>null</c> for this build's own layout. A caller packing for a
    ///     consumer from another build passes that consumer's layout.
    /// </param>
    /// <returns>
    ///     The five lanes, entry index, region table, encrypted blocks, chaining regions and constant pool. The blocks
    ///     are present only when the content is encrypted.
    /// </returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="blob" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidDataException">
    ///     Occurs when the container declares more instructions than its bytes could contain.
    /// </exception>
    public static (long[] Words, int[] DestinationOffsets, int[] SourceOffsets,
        long[] DestinationLiterals, long[] SourceLiterals, int Entry, IReadOnlyList<int> Regions,
        byte[][]? EncryptedBlocks, bool[]? Chained, bool[]? Renewable,
        (int[] Regions, int Rounds) Secret, byte[][] Constants) LoadFlat(
            byte[] blob, ulong buildSeed = 0, KeyedDispatch? map = null, LaneLayout? lanes = null)
    {
#if VMGUARDS
            if (blob is null) throw new ArgumentNullException(nameof(blob));
#endif

        using var stream = new MemoryStream(blob);
        using var reader = new BinaryReader(stream);

        var layout = BlobLayout.FromSeed(buildSeed);
        lanes ??= LaneLayout.FromSeed(buildSeed);
        var (entry, count, encrypted) = ReadHeader(reader, layout);

        // A wrong seed reads the count from arbitrary bytes and it must not size an array unchecked.
        if (count < 0 || count > blob.Length)
            throw new InvalidDataException(
                "The container declares more instructions than its own bytes could hold.");

        var words = new long[count];
        var destinationOffsets = new int[count];
        var sourceOffsets = new int[count];
        var destinationLiterals = new long[count];
        var sourceLiterals = new long[count];

        // A plain container has no block framing and the schedule is applied once the table is read.
        if (!encrypted)
        {
            var body = blob.AsSpan((int)stream.Position);
            var cursor = 0;
            for (var at = 0; at < count; at++)
                cursor = ReadInto(body, cursor, lanes, null, 0, 0, words,
                    destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals, at);

            stream.Position += cursor;
        }

        // An encrypted blob has a fixed order because its blocks sit between the two sections.
        if (!encrypted)
        {
            if (layout.ConstantsBeforeRegions)
            {
                var pool = ReadConstants(reader);
                var onlyTable = ReadRegions(reader);
                Resolve(words, onlyTable, map);
                return (words, destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals,
                    entry, onlyTable, null, null, null, ([], 0), pool);
            }

            var table = ReadRegions(reader);
            Resolve(words, table, map);
            return (words, destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals,
                entry, table, null, null, null, ([], 0), ReadConstants(reader));
        }

        var regions = ReadRegions(reader);
        var chained = ReadChaining(reader, regions.Length);
        var renewable = ReadChaining(reader, regions.Length);
        var secret = ReadSecret(reader);

        var blockCount = reader.ReadInt32();
        var blocks = new byte[blockCount][];
        for (var i = 0; i < blockCount; i++)
            blocks[i] = reader.ReadBytes(reader.ReadInt32());

        return (words, destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals,
            entry, regions, blocks, chained, renewable, secret, ReadConstants(reader));
    }

    /// <summary>Writes one block's instructions into the lanes at an absolute position.</summary>
    /// <param name="block">The block's plain bytes as written by <c>Blob.SerializeBlock</c>.</param>
    /// <param name="lanes">Where the consumer of these values expects each field.</param>
    /// <param name="map">The build's dispatch schedule. It is <c>null</c> when opcodes are in the clear.</param>
    /// <param name="region">The index of the region the block's bytes were sealed under.</param>
    /// <param name="words">The packed 64-bit lane.</param>
    /// <param name="destinationOffsets">The destination offset lane.</param>
    /// <param name="sourceOffsets">The source offset lane.</param>
    /// <param name="destinationLiterals">The destination literal lane.</param>
    /// <param name="sourceLiterals">The source literal lane.</param>
    /// <param name="at">The lane index the block's first instruction is written at.</param>
    /// <returns>How many instructions were written.</returns>
    /// <exception cref="InvalidDataException">Occurs when the bytes do not describe a block.</exception>
    public static int ReadRegion(
        ReadOnlySpan<byte> block,
        LaneLayout lanes,
        KeyedDispatch? map,
        int region,
        long[] words,
        int[] destinationOffsets,
        int[] sourceOffsets,
        long[] destinationLiterals,
        long[] sourceLiterals,
        int at)
    {
        var count = ReadRegionCount(block);

        var cursor = FirstInstruction;
        for (var offset = 0; offset < count && at + offset < words.Length; offset++)
            cursor = ReadRegionInstruction(block, cursor, lanes, map, region, offset, words,
                destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals, at + offset);

        return count;
    }

    internal static int ReadRegionCount(ReadOnlySpan<byte> block)
    {
        if (block.Length < 4)
            throw new InvalidDataException("A block's bytes end before its instruction count.");

        var count = BinaryPrimitives.ReadInt32LittleEndian(block);
        if (count < 0 || (long)count * MinimumInstructionBytes + 4 > block.Length)
#if VMGUARDS
                throw new InvalidDataException(
                    $"A block claims {count} instructions but {block.Length} bytes cannot contain them.");
#else
            throw new InvalidDataException();
#endif

        return count;
    }

    internal static int ReadRegionInstruction(
        ReadOnlySpan<byte> block,
        int cursor,
        LaneLayout lanes,
        KeyedDispatch? map,
        int region,
        int offset,
        long[] words,
        int[] destinationOffsets,
        int[] sourceOffsets,
        long[] destinationLiterals,
        long[] sourceLiterals,
        int at)
    {
        return ReadInto(block, cursor, lanes, map, region, offset, words,
            destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals, at);
    }

    internal static (int Entry, int Count, bool Encrypted) ReadHeader(BinaryReader reader, BlobLayout layout)
    {
        var entry = 0;
        var count = 0;
        var encrypted = false;
        for (var position = 0; position < BlobLayout.HeaderFieldCount; position++)
            switch (layout.HeaderFieldAt(position))
            {
                case 0:
                    entry = ReadInt(reader, layout);
                    break;
                case 1:
                    count = ReadInt(reader, layout);
                    break;
                default:
                    encrypted = reader.ReadBoolean();
                    break;
            }

        return (entry, count, encrypted);
    }

    /// <summary>Reads the regions with run derived keys and the derivation cost.</summary>
    internal static (int[] Regions, int Rounds) ReadSecret(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        var regions = new int[count];
        for (var i = 0; i < count; i++) regions[i] = reader.ReadInt32();

        return (regions, reader.ReadInt32());
    }

    /// <summary>Reads one flag per region that is set where the region chains.</summary>
    internal static bool[] ReadChaining(BinaryReader reader, int count)
    {
        var packed = reader.ReadBytes((count + 7) / 8);
        if (packed.Length != (count + 7) / 8)
            throw new InvalidDataException("The container ends before its chaining table does.");

        var chained = new bool[count];
        for (var region = 0; region < count; region++)
            chained[region] = (packed[region / 8] & (1 << (region % 8))) != 0;

        return chained;
    }

    internal static byte[][] ReadConstants(BinaryReader reader)
    {
        if (reader.BaseStream.Position >= reader.BaseStream.Length) return [];

        var count = reader.ReadInt32();
        var lengths = new int[count];
        for (var i = 0; i < count; i++)
            lengths[i] = reader.ReadInt32();

        // The entries stay masked until something reads them.
        var constants = new byte[count][];
        for (var i = 0; i < count; i++) constants[i] = reader.ReadBytes(lengths[i]);

        return constants;
    }

    internal static int[] ReadRegions(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        var regions = new int[count];
        for (var i = 0; i < count; i++)
            regions[i] = reader.ReadInt32();

        return regions;
    }

    internal static int ReadInt(BinaryReader reader, BlobLayout layout)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        reader.BaseStream.ReadExactly(bytes);

        return layout.BigEndian
            ? BinaryPrimitives.ReadInt32BigEndian(bytes)
            : BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    private static int ReadInto(
        ReadOnlySpan<byte> bytes,
        int cursor,
        LaneLayout lanes,
        KeyedDispatch? map,
        int region,
        int offset,
        long[] words,
        int[] destinationOffsets,
        int[] sourceOffsets,
        long[] destinationLiterals,
        long[] sourceLiterals,
        int at)
    {
        var stored = bytes[cursor];
        var hasSrc = bytes[cursor + 1] != 0;
        cursor += 2;

        var destination = cursor;
        destinationOffsets[at] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(destination + 2)..]);
        destinationLiterals[at] = BinaryPrimitives.ReadInt64LittleEndian(bytes[(destination + 8)..]);
        cursor += OperandBytes;

        var source = cursor;
        if (hasSrc)
        {
            sourceOffsets[at] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(source + 2)..]);
            sourceLiterals[at] = BinaryPrimitives.ReadInt64LittleEndian(bytes[(source + 8)..]);
            cursor += OperandBytes;
        }
        else
        {
            sourceOffsets[at] = 0;
            sourceLiterals[at] = 0;
        }

        // The opcode is resolved here to keep stored bytes from reaching anything downstream.
        var semantic = map is null ? stored : (byte)map.Resolve(stored, region, offset);

        words[at] = semantic
                    | ((long)(bytes[destination] | (bytes[destination + 6] != 0 ? 0x80 : 0)) << lanes.DestinationKind)
                    | ((long)bytes[destination + 1] << lanes.DestinationRegister)
                    | ((long)(hasSrc ? 1 : 0) << lanes.HasSource)
                    | (hasSrc
                        ? ((long)(bytes[source] | (bytes[source + 6] != 0 ? 0x80 : 0)) << lanes.SourceKind)
                          | ((long)bytes[source + 1] << lanes.SourceRegister)
                        : 0);

        return cursor;
    }

    /// <summary>Replaces every stored opcode byte with its semantic.</summary>
    private static void Resolve(long[] words, IReadOnlyList<int> regions, KeyedDispatch? map)
    {
        if (map is null) return;

        for (var region = 0; region < regions.Count; region++)
        {
            var lo = regions[region];
            var hi = region + 1 < regions.Count ? regions[region + 1] : words.Length;
            for (var at = lo; at < hi; at++)
                words[at] = (words[at] & ~0xFFL) | (byte)map.Resolve((byte)(words[at] & 0xFF), region, at - lo);
        }
    }
}
