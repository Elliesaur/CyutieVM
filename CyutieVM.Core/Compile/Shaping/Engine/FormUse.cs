namespace CyutieVM.Core.Compile.Shaping.Engine;

internal enum FormUse
{
    Operator,

    /// <summary>A comparison of an operator with its chosen form that an edge branches on.</summary>
    Predicate,

    /// <summary>A zero added to the half of a split constant.</summary>
    Constant
}
