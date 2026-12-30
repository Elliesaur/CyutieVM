using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Compile.Layout;

/// <summary>The frame regions set aside for one method before its blocks are lowered.</summary>
internal sealed class FrameLayout
{
    /// <summary>Gets the convention for the register allocator. Its spill budget is already reduced.</summary>
    public required CallConvention AllocationConvention { get; init; }

    /// <summary>Gets each struct-returning site's buffer offset or <c>null</c> when this method makes none.</summary>
    public required IReadOnlyDictionary<CilInstruction, int>? ReturnBufferOffsets { get; init; }

    /// <summary>
    ///     Gets the FP-relative base offset of each memory-backed local or parameter. The key is the
    ///     <see cref="AsmResolver.DotNet.Code.Cil.CilLocalVariable" /> or
    ///     <see cref="AsmResolver.DotNet.Collections.Parameter" /> that the instruction operand refers to. The value is
    ///     <c>null</c> when this method has none.
    /// </summary>
    public required IReadOnlyDictionary<object, int>? MemoryBackedSlotOffsets { get; init; }

    /// <summary>Maps the FP-relative offset of each region wider than a scalar slot to its cell count.</summary>
    public IReadOnlyDictionary<int, int> RegionCells { get; init; } = new Dictionary<int, int>();

    /// <summary>
    ///     Gets the FP-relative offset of every cell the prologue zeroes before any block runs.
    /// </summary>
    public required IReadOnlyList<int> ZeroInitializedCells { get; init; }

    /// <summary>Gets the writes that seed the regions of memory-backed parameters.</summary>
    public required IReadOnlyList<(int BaseOffset, int FieldOffset, int FlatArgIndex)> ParameterPrologueWrites
    {
        get;
        init;
    }

    /// <summary>Gets the block those writes run at or <c>null</c>.</summary>
    public required Block? ParameterPrologueBlock { get; init; }
}
