namespace CyutieVM.Core.Vm;

/// <summary>Represents one decoded instruction: an opcode and up to two operands.</summary>
public readonly struct Instruction
{
    /// <summary>Gets the opcode.</summary>
    public Opcode Op { get; }

    /// <summary>Gets the destination operand.</summary>
    public Operand Dst { get; }

    /// <summary>Gets the source operand.</summary>
    public Operand Src { get; }

    /// <summary>Gets a value indicating whether a source operand is present.</summary>
    public bool HasSrc { get; }

    /// <summary>Initializes a single-operand instruction.</summary>
    /// <param name="op">The opcode.</param>
    /// <param name="dst">The destination operand.</param>
    public Instruction(Opcode op, Operand dst)
    {
        Op = op;
        Dst = dst;
        Src = default;
        HasSrc = false;
    }

    /// <summary>Initializes a two-operand instruction.</summary>
    /// <param name="op">The opcode.</param>
    /// <param name="dst">The destination operand.</param>
    /// <param name="src">The source operand.</param>
    public Instruction(Opcode op, Operand dst, Operand src)
    {
        Op = op;
        Dst = dst;
        Src = src;
        HasSrc = true;
    }

#if VMGUARDS
        /// <inheritdoc />
        public override string ToString()
        {
            return HasSrc ? $"{Op} {Dst}, {Src}" : $"{Op} {Dst}";
        }
#endif
}
