namespace CyutieVM.Core.Generate.Lift;

internal enum OperatorShape
{
    /// <summary>One operation of the named effect that cannot fault.</summary>
    Direct,

    /// <summary>One operation of the named effect that can fault.</summary>
    Checked,

    /// <summary>
    ///     Raises on a zero divisor. A signed one also raises if the quotient does not fit the operand width.
    /// </summary>
    Divided,

    /// <summary>
    ///     One operation of the named effect followed by a raise if the result does not fit the operand width.
    /// </summary>
    Overflows,

    /// <summary>
    ///     A check of the named relation that raises if it fails and otherwise returns its first operand.
    /// </summary>
    Guarded,

    /// <summary>A raise on a condition the graph computed.</summary>
    Raises,

    Constant,

    Parameter,

    /// <summary>A value defined by another stretch of the same program.</summary>
    Arrives,

    /// <summary>The graph's own ordering. It becomes no operation.</summary>
    Orders,

    /// <summary>The same value as its first operand.</summary>
    Aliases,

    /// <summary>The position in the program list of the program an invocation refers to.</summary>
    Names,

    Addresses,

    /// <summary>An instruction the compiler treats as opaque.</summary>
    Refused
}
