namespace CyutieVM.Core.Protection.Mba;

/// <summary>The bitwise functions of two variables that every mixed boolean rewrite chooses from.</summary>
internal static class BitwiseBasis
{
    /// <summary>The functions in the order that a choice indexes them.</summary>
    public static readonly BitwiseFunction[] Functions =
    [
        new("x", [false, false, true, true]),
        new("y", [false, true, false, true]),
        new("x&y", [false, false, false, true]),
        new("x|y", [false, true, true, true]),
        new("x^y", [false, true, true, false]),
        new("~x&y", [false, true, false, false]),
        new("x&~y", [false, false, true, false]),
        new("~(x|y)", [true, false, false, false]),
        new("~(x&y)", [true, true, true, false]),
        new("~(x^y)", [true, false, false, true]),
        new("~x", [true, true, false, false]),
        new("~y", [true, false, true, false]),
        new("~0", [true, true, true, true])
    ];
}
