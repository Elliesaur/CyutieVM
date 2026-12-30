namespace CyutieVM.Core.Compile.Describing;

/// <summary>Specifies the operation of one node of a described expression.</summary>
internal enum DerivationOperator
{
    Add,

    Multiply,

    Xor,

    And,

    Or,

    ShiftLeft,

    ShiftRightUnsigned
}
