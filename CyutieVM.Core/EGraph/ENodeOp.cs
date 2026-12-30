namespace CyutieVM.Core.EGraph;

internal enum ENodeOp : byte
{
    Const,
    Param,
    Add,
    Sub,
    Mul,
    Div,
    Rem,
    DivUn,
    RemUn,

    /// <summary>Integer addition that faults on overflow. Aux is the operand width in bits.</summary>
    AddOvf,

    /// <summary>Integer subtraction that faults on overflow. Aux is the operand width in bits.</summary>
    SubOvf,

    /// <summary>Integer multiplication that faults on overflow. Aux is the operand width in bits.</summary>
    MulOvf,

    /// <summary>
    ///     Raises a fault when the first child is nonzero. The second child is the incoming effect and Aux is the fault
    ///     kind.
    /// </summary>
    RaiseIf,

    NullCheck,

    ExceptionObject,

    /// <summary>The mask that replaces the runtime type of the in-flight exception.</summary>
    ExceptionKey,

    /// <summary>Pins a faulting computation into the effect chain. The value is unchanged.</summary>
    FaultingValue,
    And,
    Or,
    Xor,
    Not,
    Shl,
    Shr,

    /// <summary>A comparison with the selector in Aux.</summary>
    Cmp,
    Load,
    Store,
    Region,

    /// <summary>Children are a comparison, the two values to choose between and a region.</summary>
    SelectOnCompare,

    /// <summary>
    ///     Children[0] is a zero-or-one condition, Children[1] the result for one and Children[2] the result for zero.
    ///     All three are computed in the same block.
    /// </summary>
    Select,
    Call,
    Return,

    /// <summary>The link-time base address of a method. Aux is its program index.</summary>
    MethodAddr,

    /// <summary>A virtual call through the receiver's dispatch vector. Aux is the convention id.</summary>
    CallVirt,

    /// <summary>A call across the host boundary. Aux is the external thunk index.</summary>
    Syscall,

    /// <summary>
    ///     Faults when the key at offset Aux of a <c>castclass</c> receiver differs from Constant. Otherwise passes the
    ///     receiver through.
    /// </summary>
    CastCheck,

    /// <summary>
    ///     Faults unless <c>0 &lt;= index &lt; length</c> and passes the index through. Children[0] is the index and
    ///     Children[1] the length.
    /// </summary>
    BoundsCheck,

    /// <summary>An effect token threading memory and flag order.</summary>
    Effect,

    /// <summary>
    ///     The address <c>FP + Aux</c> of a frame slot as a plain integer with no effect. It remains valid when passed
    ///     to a callee.
    /// </summary>
    FrameAddr,

    /// <summary>A placeholder leaf for an SSA value that is live into the block.</summary>
    BlockInput,

    /// <summary>
    ///     Narrows a child to a smaller integer width. <see cref="ENode.Aux" /> contains the width and signedness
    ///     packed by <see cref="Values.TruncateAux" />.
    /// </summary>
    Truncate,

    /// <summary>
    ///     An opaque instruction whose children are its operands. Aux is its index in the
    ///     <see cref="Front.Cil.InstructionTable" /> table.
    /// </summary>
    Stored
}
