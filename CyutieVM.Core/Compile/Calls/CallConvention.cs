using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents one method's frame layout, argument homes and result.</summary>
internal sealed class CallConvention
{
    /// <summary>The frame cells reserved below the slots of every method.</summary>
    public const int ReservedLowCells = 3;

    /// <summary>The fixed FP-relative cell where a faulting callee records the exception it is unwinding.</summary>
    public const int PendingExceptionOffset = MemoryMap.PendingExceptionOffset;

    /// <summary>The fixed FP-relative cell where a faulting callee records the object it is unwinding.</summary>
    public const int PendingExceptionObjectOffset = MemoryMap.PendingExceptionObjectOffset;

    /// <summary>The fixed FP-relative cell that stores the value this frame was entered with.</summary>
    public const int PathValueOffset = MemoryMap.PathValueOffset;

    public required int MethodId { get; init; }

    /// <summary>Gets the size of this method's frame in memory cells.</summary>
    public required int FrameSize { get; init; }

    /// <summary>Gets the FP offset of the spill region. It lies above every convention slot.</summary>
    public required int SpillBaseOffset { get; init; }

    public required int SpillSlotCount { get; init; }

    /// <summary>
    ///     Gets how many cells this method reserves for its fixed regions. They lie above every other band.
    /// </summary>
    public int ReservedCellCount { get; init; }

    public required int SavedRaOffset { get; init; }

    /// <summary>Gets the FP offset of the slot where a caller saves the frame pointer to restore.</summary>
    public required int SavedFpOffset { get; init; }

    public required IReadOnlyList<ValueLocation> Arguments { get; init; }

    public required ValueLocation ReturnValue { get; init; }

    public required IReadOnlyList<(byte Register, int FrameOffset)> CalleeSaved { get; init; }
}
