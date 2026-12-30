using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.ExceptionHandling;

/// <summary>
///     Represents the handler table in a method's frame. The prologue writes it and the unwinder reads it.
/// </summary>
internal sealed class EhFrame
{
    public const int PlainFixedCells = 6;

    public const int FilterFixedCells = 8;

    private const int FinallyReturnCell = 2;

    private const int ExceptionObjectCell = 3;

    private const int FilterReturnCell = 4;

    private const int FilterVerdictCell = 5;

    /// <summary>The cells of a descriptor without a filter: kind, type key, address and enclosing link.</summary>
    public const int PlainDescriptorWidth = 4;

    public const int FilterDescriptorWidth = 5;

    private readonly int _base;

    private EhFrame(int baseOffset, IReadOnlyList<EhDescriptor> handlers, int finallyLocalCount,
        int spillBaseOffset, int spillCellCount)
    {
        _base = baseOffset;
        Handlers = handlers;
        FinallyLocalCount = finallyLocalCount;
        SpillBaseOffset = spillBaseOffset;
        SpillCellCount = spillCellCount;
        FixedCells = RunsFilters ? FilterFixedCells : PlainFixedCells;
        DescriptorWidth = RunsFilters ? FilterDescriptorWidth : PlainDescriptorWidth;
    }

    public int FixedCells { get; }

    public int DescriptorWidth { get; }

    /// <summary>Gets how many registers the unwinder's walk clobbers and saves across a transfer.</summary>
    public static int SavedRegisterCount => RegisterLayout.ProtocolRegisterCount;

    public IReadOnlyList<EhDescriptor> Handlers { get; }

    /// <summary>Gets whether any clause is filtered. The unwinder then runs user code.</summary>
    public bool RunsFilters => Handlers.Any(h => h.FilterBlock is not null);

    public bool RunsFinallys => Handlers.Any(h => h.IsFinally);

    /// <summary>Gets the FP-relative first cell of this method's spill band.</summary>
    public int SpillBaseOffset { get; }

    public int SpillCellCount { get; }

    /// <summary>Gets how many locals finally handlers touch. Each has one stable cell.</summary>
    public int FinallyLocalCount { get; }

    public int ActiveHandlerOffset => _base + 0;

    public int ExceptionKeyOffset => _base + 1;

    public int FinallyReturnOffset => _base + FinallyReturnCell;

    public int ExceptionObjectOffset => _base + ExceptionObjectCell;

    public int ParkedWalkOffset => _base + FixedCells - 2;

    public int SavedMatchOffset => _base + FixedCells - 1;

    public int FilterReturnOffset => _base + FilterReturnCell;

    public int FilterVerdictOffset => _base + FilterVerdictCell;

    public int SavedRegisterOffset(int i)
    {
        return _base + FixedCells + i;
    }

    public int DescriptorOffset(int slot)
    {
        return _base + FixedCells + SavedRegisterCount + slot * DescriptorWidth;
    }

    public int FinallyLocalOffset(int i)
    {
        return _base + FixedCells + SavedRegisterCount + Handlers.Count * DescriptorWidth + i;
    }

    public static int CellCount(int handlerCount, int finallyLocalCount, bool runsFilters)
    {
        return (runsFilters ? FilterFixedCells : PlainFixedCells) + SavedRegisterCount
                                                                  + handlerCount * (runsFilters
                                                                      ? FilterDescriptorWidth
                                                                      : PlainDescriptorWidth)
                                                                  + finallyLocalCount;
    }

    /// <summary>Builds the table over the cells left free by the allocator's shrunk spill band.</summary>
    public static EhFrame Build(int tableBase, IReadOnlyList<EhDescriptor> handlers, int finallyLocalCount,
        int spillBaseOffset, int spillCellCount)
    {
        return new EhFrame(tableBase, handlers, finallyLocalCount, spillBaseOffset, spillCellCount);
    }
}
