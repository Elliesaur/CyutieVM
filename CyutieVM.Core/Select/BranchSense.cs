namespace CyutieVM.Core.Select;

/// <summary>Specifies which outcomes of a comparison a branch is taken on.</summary>
[Flags]
internal enum BranchSense
{
    Never = 0,

    Less = 1,

    Equal = 2,

    LessOrEqual = Less | Equal,

    Greater = 4,

    NotEqual = Less | Greater,

    GreaterOrEqual = Equal | Greater,

    Always = Less | Equal | Greater
}
