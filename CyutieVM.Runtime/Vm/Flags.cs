namespace CyutieVM.Core.Vm;

/// <summary>The interpreter's flags word. <see cref="Opcode.Add" /> sets its four arithmetic flags.</summary>
[Flags]
public enum Flags : byte
{
    /// <summary>No flag is set.</summary>
    None = 0,

    /// <summary>The last arithmetic result was zero.</summary>
    Zero = 1 << 0,

    /// <summary>The last arithmetic result was negative.</summary>
    Signed = 1 << 1,

    /// <summary>The last arithmetic operation overflowed signed range.</summary>
    Overflow = 1 << 2,

    /// <summary>The last arithmetic operation produced a carry or borrow.</summary>
    Carry = 1 << 3
}
