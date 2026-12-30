using CyutieVM.Core.Values;

namespace CyutieVM.Core.Vm.Blocks;

/// <summary>Decodes a serialized instruction stream back into instructions.</summary>
public static class BlobDecoder
{
    /// <summary>The fewest bytes one instruction can occupy with its opcode, source flag and one operand.</summary>
    private const int MinimumInstructionBytes = 18;

    /// <summary>Decodes a blob written by <see cref="Blob" /> into its parts.</summary>
    /// <param name="blob">The serialized byte array.</param>
    /// <param name="buildSeed">The seed of the constant pool's mask. Zero reads the pool in the clear.</param>
    /// <returns>
    ///     The instructions, entry index, region table, encrypted blocks, chaining bits, run derived regions with their
    ///     rounds and constant pool. The blocks are <c>null</c> when the content is not encrypted.
    /// </returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="blob" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidDataException">
    ///     Occurs when the container declares more instructions than its bytes could contain.
    /// </exception>
    public static (Instruction[] Code, int Entry, IReadOnlyList<int> Regions, byte[][]? EncryptedBlocks,
        bool[]? Chained, (int[] Regions, int Rounds) Secret, byte[][] Constants) Load(byte[] blob, ulong buildSeed = 0)
    {
#if VMGUARDS
            if (blob is null) throw new ArgumentNullException(nameof(blob));
#endif

        using var stream = new MemoryStream(blob);
        using var reader = new BinaryReader(stream);

        var layout = BlobLayout.FromSeed(buildSeed);
        var (entry, count, encrypted) = BlobLoader.ReadHeader(reader, layout);

        // A wrong seed reads the count from arbitrary bytes and it must not size an array unchecked.
        if (count < 0 || count > blob.Length)
            throw new InvalidDataException(
                "The container declares more instructions than its own bytes could hold.");

        var code = new Instruction[count];
        if (!encrypted)
            for (var i = 0; i < count; i++)
            {
                var op = (Opcode)reader.ReadByte();
                var hasSrc = reader.ReadBoolean();
                var dst = ReadOperand(reader);
                code[i] = hasSrc ? new Instruction(op, dst, ReadOperand(reader)) : new Instruction(op, dst);
            }

        // An encrypted blob has a fixed order because its blocks sit between the two sections.
        if (!encrypted)
        {
            if (layout.ConstantsBeforeRegions)
            {
                var pool = BlobLoader.ReadConstants(reader);
                return (code, entry, BlobLoader.ReadRegions(reader), null, null, ([], 0), pool);
            }

            var table = BlobLoader.ReadRegions(reader);
            return (code, entry, table, null, null, ([], 0), BlobLoader.ReadConstants(reader));
        }

        var regions = BlobLoader.ReadRegions(reader);
        var chained = BlobLoader.ReadChaining(reader, regions.Length);

        // The renewal bits are unused here. They are read to keep the later fields at the right offset.
        BlobLoader.ReadChaining(reader, regions.Length);
        var secret = BlobLoader.ReadSecret(reader);

        var blockCount = reader.ReadInt32();
        var blocks = new byte[blockCount][];
        for (var i = 0; i < blockCount; i++)
            blocks[i] = reader.ReadBytes(reader.ReadInt32());

        return (code, entry, regions, blocks, chained, secret, BlobLoader.ReadConstants(reader));
    }

    /// <summary>Decodes one block's instructions from the shape <c>Blob.SerializeBlock</c> writes.</summary>
    /// <param name="block">The encoded block bytes.</param>
    /// <returns>The block's instructions.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="block" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidDataException">Occurs when the bytes do not describe a block.</exception>
    public static Instruction[] LoadBlock(byte[] block)
    {
#if VMGUARDS
            if (block is null) throw new ArgumentNullException(nameof(block));
#endif
        if (block.Length < 4)
            throw new InvalidDataException("A block's bytes end before its instruction count.");

        using var stream = new MemoryStream(block);
        using var reader = new BinaryReader(stream);

        var count = reader.ReadInt32();
        if (count < 0 || (long)count * MinimumInstructionBytes + 4 > block.Length)
#if VMGUARDS
                throw new InvalidDataException(
                    $"A block claims {count} instructions but {block.Length} bytes cannot contain them.");
#else
            throw new InvalidDataException();
#endif

        var code = new Instruction[count];
        for (var i = 0; i < count; i++)
        {
            var op = (Opcode)reader.ReadByte();
            var hasSrc = reader.ReadBoolean();
            var dst = ReadOperand(reader);
            code[i] = hasSrc ? new Instruction(op, dst, ReadOperand(reader)) : new Instruction(op, dst);
        }

        return code;
    }

    private static Operand ReadOperand(BinaryReader reader)
    {
        var kind = (OperandKind)reader.ReadByte();
        var register = reader.ReadByte();
        var offset = reader.ReadInt32();
        var indirect = reader.ReadBoolean();
        var tag = (ValueTag)reader.ReadByte();
        var bits = reader.ReadInt64();
        var immediate = tag switch
        {
            ValueTag.F64 => Value.F64(BitConverter.Int64BitsToDouble(bits)),
            ValueTag.Ref => Value.Ref(bits),
            _ => Value.I64(bits)
        };

        return kind switch
        {
            OperandKind.Register => Operand.Reg(register),
            OperandKind.Immediate => Operand.Imm(immediate),
            OperandKind.Memory => Operand.Mem(register, offset),
            OperandKind.Target => indirect ? Operand.TargetReg(register) : Operand.TargetAddr(offset),
            OperandKind.SyscallIndex => Operand.Syscall(offset),
#if VMGUARDS
                _ => throw new InvalidDataException($"Unknown operand kind {kind} in blob.")
#else
            _ => Operand.Reg(0)
#endif
        };
    }
}
