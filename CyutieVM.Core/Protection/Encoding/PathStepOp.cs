namespace CyutieVM.Core.Protection.Encoding;

/// <summary>What one step of a path value's mask does to the value it is folding.</summary>
internal enum PathStepOp
{
    ShiftXor = 0,

    ShiftOr = 1,

    ShiftAdd = 2,

    ShiftAndNot = 3
}
