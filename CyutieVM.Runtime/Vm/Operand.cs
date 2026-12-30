using CyutieVM.Core.Values;

namespace CyutieVM.Core.Vm;

/// <summary>Represents one instruction operand.</summary>
public readonly struct Operand
{
    /// <summary>Gets how the operand identifies its data.</summary>
    public OperandKind Kind { get; }

    /// <summary>Gets the register number of a register operand, memory base or indirect target.</summary>
    public byte Register { get; }

    /// <summary>Gets the signed offset of a memory operand or the absolute address of a direct target.</summary>
    public int Offset { get; }

    /// <summary>Literal payload for Immediate.</summary>
    public Value Immediate { get; }

    /// <summary>True when a Target names a register.</summary>
    public bool IsIndirect { get; }

    private Operand(OperandKind kind, byte register, int offset, Value immediate, bool indirect)
    {
        Kind = kind;
        Register = register;
        Offset = offset;
        Immediate = immediate;
        IsIndirect = indirect;
    }

    /// <summary>Creates a register operand.</summary>
    /// <param name="n">The register number.</param>
    /// <returns>A register operand for register <paramref name="n" />.</returns>
    public static Operand Reg(byte n)
    {
        return new Operand(OperandKind.Register, n, 0, default, false);
    }

    /// <summary>Creates an immediate operand.</summary>
    /// <param name="v">The literal payload.</param>
    /// <returns>An immediate operand with the value <paramref name="v" />.</returns>
    public static Operand Imm(Value v)
    {
        return new Operand(OperandKind.Immediate, 0, 0, v, false);
    }

    /// <summary>Creates a memory operand from a base register and signed offset.</summary>
    /// <param name="baseReg">The base register.</param>
    /// <param name="offset">The signed offset.</param>
    /// <returns>A memory operand.</returns>
    public static Operand Mem(byte baseReg, int offset)
    {
        return new Operand(OperandKind.Memory, baseReg, offset, default, false);
    }

    /// <summary>Creates a direct jump target from an absolute address.</summary>
    /// <param name="address">The absolute target address.</param>
    /// <returns>A direct jump target.</returns>
    public static Operand TargetAddr(int address)
    {
        return new Operand(OperandKind.Target, 0, address, default, false);
    }

    /// <summary>Creates an indirect jump target that refers to a register.</summary>
    /// <param name="register">The register holding the target address.</param>
    /// <returns>An indirect jump target.</returns>
    public static Operand TargetReg(byte register)
    {
        return new Operand(OperandKind.Target, register, 0, default, true);
    }

    /// <summary>Creates a syscall-index operand.</summary>
    /// <param name="index">The index into the syscall table.</param>
    /// <returns>A syscall-index operand.</returns>
    public static Operand Syscall(int index)
    {
        return new Operand(OperandKind.SyscallIndex, 0, index, default, false);
    }

#if VMGUARDS
        /// <inheritdoc />
        public override string ToString()
        {
            return Kind switch
            {
                OperandKind.Register => $"R{Register}",
                OperandKind.Immediate => $"#{Immediate}",
                OperandKind.Memory => $"[R{Register}{(Offset >= 0 ? "+" : "")}{Offset}]",
                OperandKind.Target => IsIndirect ? $"@R{Register}" : $"@0x{Offset:x}",
                OperandKind.SyscallIndex => $"svc:{Offset}",
                _ => "?"
            };
        }
#endif
}
