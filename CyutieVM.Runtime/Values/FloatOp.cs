namespace CyutieVM.Core.Values;

internal enum FloatOp
{
    Add = 0,

    Sub = 1,

    Mul = 2,

    Div = 3,

    Rem = 4,

    Neg = 5,

    FromInt64 = 6,

    FromUInt64 = 7,

    ToSingle = 8,

    ToInt64 = 9,

    CompareEqual = 10,

    CompareLess = 11,

    CompareGreater = 12,

    CompareLessUnordered = 13,

    CompareGreaterUnordered = 14,

    IsFinite = 15
}
