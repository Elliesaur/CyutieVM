namespace CyutieVM.Core.Select.Sets;

internal enum OperationGroup
{
    /// <summary>Computes each bit of the result independently of every other bit.</summary>
    Bitwise,

    /// <summary>Propagates information from one bit position into the next.</summary>
    Arithmetic,

    /// <summary>Moves bits in either direction to positions the operand chooses.</summary>
    BitMovement,

    /// <summary>Transfers control on what a flag setter left.</summary>
    Conditional,

    /// <summary>Leaves the program for the host and returns with a result.</summary>
    External
}
