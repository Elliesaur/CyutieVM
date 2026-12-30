using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Vm;

/// <summary>Reads the instructions of an x64 processor one at a time.</summary>
public static unsafe class MachineCode
{
    /// <summary>What <see cref="Read" /> returns for an instruction no compiled method has.</summary>
    public const int Unwritten = 0;

    /// <summary>The offset added to operation numbers of the second table with the 0F prefix.</summary>
    public const int Second = 0x100;

    /// <summary>The most prefixes of an instruction. Only padding has many.</summary>
    private const int MostPrefixes = 10;

    /// <summary>Reads one instruction and returns its size, operation and operand byte.</summary>
    /// <param name="at">The address of the instruction. Nothing past the instruction is read.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static int Read(nint at)
    {
        var start = at;
        var isNarrow = false;
        int code = *(byte*)at++;
        while (code is 0x2E or 0x64 or 0x65 or 0x66 or 0xF0 or 0xF2 or 0xF3)
        {
            if (at - start > MostPrefixes) return Unwritten;

            isNarrow |= code == 0x66;
            code = *(byte*)at++;
        }

        var extension = 0;
        if ((code & 0xF0) == 0x40)
        {
            extension = code & 0x0F;
            code = *(byte*)at++;
        }

        var table = 0;
        switch (code)
        {
            case 0x0F:
                code = *(byte*)at++;
                table = code switch { 0x38 => 2, 0x3A => 3, _ => 1 };
                if (table > 1) code = *(byte*)at++;
                break;
            case 0xC5:
                table = 1;
                code = *(byte*)(at + 1);
                at += 2;
                break;
            case 0xC4:
                table = *(byte*)at & 0x1F;
                code = *(byte*)(at + 2);
                at += 3;
                break;
            case 0x62:
                table = *(byte*)at & 0x07;
                code = *(byte*)(at + 3);
                at += 4;
                break;
        }

        if (!IsWritten(table, code)) return Unwritten;

        var operand = 0;
        if (HasOperand(table, code))
        {
            operand = *(byte*)at++;
            at += AddressSize(operand, at);
        }

        at += ConstantSize(table, code, operand, isNarrow, (extension & 8) != 0);

        return (int)(at - start) | (extension << 4) | (operand << 8) | (code << 16) | (table << 24);
    }

    /// <summary>Returns the size of an instruction that was read.</summary>
    public static int SizeOf(int read)
    {
        return read & 0x0F;
    }

    /// <summary>
    ///     Returns the register extension bits of the prefix. The lowest bit is for the operand that can be memory and
    ///     the third bit is for the other one.
    /// </summary>
    public static int ExtensionOf(int read)
    {
        return (read >> 4) & 0x0F;
    }

    /// <summary>Returns the byte that names the operands of an instruction or zero if it has none.</summary>
    public static int OperandOf(int read)
    {
        return (read >> 8) & 0xFF;
    }

    /// <summary>Returns the number of the operation of an instruction in its table.</summary>
    public static int OperationOf(int read)
    {
        return read >> 16;
    }

    // A memory operand can have a second byte that names two registers and a displacement.
    private static int AddressSize(int operand, nint at)
    {
        var mode = operand >> 6;
        var register = operand & 7;
        if (mode == 3) return 0;

        var size = register == 4 ? 1 : 0;
        if (mode == 0)
        {
            var hasDistance = register == 5 || (register == 4 && (*(byte*)at & 7) == 5);

            return hasDistance ? size + sizeof(int) : size;
        }

        return mode == 1 ? size + 1 : size + sizeof(int);
    }

    private static bool IsWritten(int table, int code)
    {
        return table switch
        {
            0 => code switch
            {
                < 0x40 => (code & 7) < 6,
                < 0x60 => true,
                0x63 => true,
                < 0x68 => false,
                0x82 or 0x8F => false,
                < 0x9A => true,
                < 0xA4 => false,
                < 0xC4 => true,
                0xC6 or 0xC7 or 0xCC => true,
                >= 0xD0 and <= 0xD3 => true,
                0xE8 or 0xE9 or 0xEB => true,
                0xF6 or 0xF7 or 0xFE or 0xFF => true,
                _ => false
            },
            1 => code is >= 0x0B and not (0x0C or 0x0E or 0x0F or 0x1E or 0x24 or 0x25 or 0x26 or 0x27),
            _ => table < 7 && table != 4
        };
    }

    private static bool HasOperand(int table, int code)
    {
        return table switch
        {
            0 => code switch
            {
                < 0x40 => (code & 7) < 4,
                0x63 or 0x69 or 0x6B => true,
                >= 0x80 and < 0x90 => true,
                0xC0 or 0xC1 or 0xC6 or 0xC7 => true,
                >= 0xD0 and < 0xD4 => true,
                0xF6 or 0xF7 or 0xFE or 0xFF => true,
                _ => false
            },
            1 => code is not (0x0B or 0x31 or 0x77 or 0xA2 or (>= 0x80 and < 0x90) or (>= 0xC8 and < 0xD0)),
            _ => true
        };
    }

    private static int ConstantSize(int table, int code, int operand, bool isNarrow, bool isWide)
    {
        var whole = isNarrow ? sizeof(short) : sizeof(int);
        switch (table)
        {
            case 0:
                return code switch
                {
                    < 0x40 => (code & 7) switch { 4 => 1, 5 => whole, _ => 0 },
                    0x68 or 0xE8 or 0xE9 => sizeof(int),
                    0x69 or 0x81 or 0xA9 or 0xC7 => whole,
                    0x6A or 0x6B or 0x80 or 0x83 or 0xA8 or 0xC0 or 0xC1 or 0xC6 or 0xEB => 1,
                    >= 0x70 and < 0x80 => 1,
                    >= 0xB0 and < 0xB8 => 1,
                    >= 0xB8 and < 0xC0 => isWide ? sizeof(long) : whole,
                    0xC2 => sizeof(short),
                    0xF6 when (operand & 0x30) == 0 => 1,
                    0xF7 when (operand & 0x30) == 0 => whole,
                    _ => 0
                };
            case 1:
                return code switch
                {
                    >= 0x80 and < 0x90 => sizeof(int),
                    (>= 0x70 and < 0x74) or 0xA4 or 0xAC or 0xBA or 0xC2 or 0xC4 or 0xC5 or 0xC6 => 1,
                    _ => 0
                };
            default:
                return table == 3 ? 1 : 0;
        }
    }
}
