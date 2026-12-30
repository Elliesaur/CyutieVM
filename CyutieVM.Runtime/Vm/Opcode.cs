namespace CyutieVM.Core.Vm;

/// <summary>Identifies the operations the backend emits. The first eight are this machine's complete set.</summary>
public enum Opcode : byte
{
    /// <summary>Adds integers or moves a value over any operand kind and sets the arithmetic flags.</summary>
    Add = 0,

    /// <summary>Branch if the last compare had left strictly less than right.</summary>
    JumpLessThan = 1,

    /// <summary>Branch if the last compare had left less than or equal to right.</summary>
    JumpLessThanEqual = 2,

    /// <summary>
    ///     Bitwise and. Together with <see cref="Not" /> it can express <c>or</c>, <c>xor</c> and <c>nor</c>.
    /// </summary>
    And = 3,

    /// <summary>Bitwise complement.</summary>
    Not = 4,

    /// <summary>Logical left shift.</summary>
    LeftShift = 5,

    /// <summary>Logical right shift.</summary>
    RightShift = 6,

    /// <summary>Call across the host boundary by table index.</summary>
    Syscall = 7,

    /// <summary>Overwrite a destination with an operand.</summary>
    Move = 8,

    /// <summary>Overwrite a destination with the complement of an operand.</summary>
    Complement = 9,

    /// <summary>Overwrite a destination with the two's complement of an operand.</summary>
    Negate = 10,

    /// <summary>Bitwise or. Only a chosen set may include it.</summary>
    Or = 11,

    /// <summary>Bitwise exclusive or. Only a chosen set may include it.</summary>
    Xor = 12,

    /// <summary>Integer multiply. Only a chosen set may include it.</summary>
    Multiply = 13,

    /// <summary>Unsigned divide. Only a chosen set may include it.</summary>
    DivideUnsigned = 14,

    /// <summary>Unsigned remainder. Only a chosen set may include it.</summary>
    RemainderUnsigned = 15,

    /// <summary>Signed divide. Only a chosen set may include it.</summary>
    Divide = 16,

    /// <summary>Signed remainder. Only a chosen set may include it.</summary>
    Remainder = 17,

    /// <summary>Branch if the last compare had its two operands equal.</summary>
    JumpEqual = 18,

    /// <summary>Branch if the last compare had its two operands unequal.</summary>
    JumpNotEqual = 19,

    /// <summary>Branch if the last compare had left strictly greater than right.</summary>
    JumpGreater = 20,

    /// <summary>Branch if the last compare had left greater than or equal to right.</summary>
    JumpGreaterOrEqual = 21
}
