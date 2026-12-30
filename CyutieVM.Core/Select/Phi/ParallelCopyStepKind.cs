namespace CyutieVM.Core.Select.Phi;

internal enum ParallelCopyStepKind
{
    /// <summary>A copy of <c>Src</c> into a <c>Dst</c> that no pending step reads.</summary>
    Move,

    MoveToTemp,

    /// <summary>Restores <c>TempSlot</c> into <c>Dst</c> after its <see cref="MoveToTemp" />.</summary>
    MoveFromTemp
}
