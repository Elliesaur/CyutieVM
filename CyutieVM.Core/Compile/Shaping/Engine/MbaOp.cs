namespace CyutieVM.Core.Compile.Shaping.Engine;

internal enum MbaOp
{
    Leaf,

    Constant,

    /// <summary>A key value in the body that the compile believes equals the node's number.</summary>
    Key,

    Not,

    Negate,

    Add,

    Subtract,

    And,

    Or,

    Xor,

    Multiply,

    ShiftLeft
}
