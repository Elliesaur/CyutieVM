namespace CyutieVM.Core.Vm;

/// <summary>How an <see cref="Operand" /> identifies its data.</summary>
public enum OperandKind : byte
{
    /// <summary>A numbered register.</summary>
    Register = 0,

    /// <summary>An immediate literal value that may be encoded.</summary>
    Immediate = 1,

    /// <summary>A memory reference: base register plus signed offset.</summary>
    Memory = 2,

    /// <summary>A jump target that is an absolute address or an indirect register.</summary>
    Target = 3,

    /// <summary>An index into the syscall table.</summary>
    SyscallIndex = 4
}
