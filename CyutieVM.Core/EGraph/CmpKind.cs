namespace CyutieVM.Core.EGraph;

/// <summary>The comparison kinds stored in the auxiliary slot of a <see cref="ENodeOp.Cmp" /> node.</summary>
internal static class CmpKind
{
    public const int Equal = 0;

    public const int Less = 1;

    public const int Greater = 2;
}
