namespace CyutieVM.Core.Select.Sets;

/// <summary>Specifies the roles beyond computing a value that one operation of a set can serve.</summary>
[Flags]
internal enum OperationRole
{
    None = 0,

    /// <summary>Copies one operand into a cleared destination.</summary>
    Move = 1,

    Clear = 2,

    FlagSetter = 4
}
