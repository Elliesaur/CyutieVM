namespace CyutieVM.Core.Select.Phi;

/// <summary>Represents one step that <see cref="PhiResolver.SequenceParallelCopies{TLoc}" /> emits.</summary>
internal sealed record ParallelCopyStep<TLoc>
{
    public required ParallelCopyStepKind Kind { get; init; }

    /// <summary>Gets the location a <c>Move</c> or <c>MoveFromTemp</c> step writes.</summary>
    public TLoc Dst { get; private init; } = default!;

    /// <summary>Gets the location a <c>Move</c> or <c>MoveToTemp</c> step reads.</summary>
    public TLoc Src { get; private init; } = default!;

    /// <summary>
    ///     Gets the temp slot of a <c>MoveToTemp</c> or <c>MoveFromTemp</c> step. Each broken cycle has its own slot.
    /// </summary>
    public int TempSlot { get; private init; }

    public static ParallelCopyStep<TLoc> Move(TLoc dst, TLoc src)
    {
        return new ParallelCopyStep<TLoc> { Kind = ParallelCopyStepKind.Move, Dst = dst, Src = src };
    }

    public static ParallelCopyStep<TLoc> MoveToTemp(int tempSlot, TLoc src)
    {
        return new ParallelCopyStep<TLoc> { Kind = ParallelCopyStepKind.MoveToTemp, TempSlot = tempSlot, Src = src };
    }

    public static ParallelCopyStep<TLoc> MoveFromTemp(TLoc dst, int tempSlot)
    {
        return new ParallelCopyStep<TLoc> { Kind = ParallelCopyStepKind.MoveFromTemp, Dst = dst, TempSlot = tempSlot };
    }
}
