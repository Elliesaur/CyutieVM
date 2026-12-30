using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Layout;

internal sealed class ObjectLayout
{
    /// <summary>Gets how many cells the exception save band contains.</summary>
    public static int ExceptionSaveCells(RegisterLayout registers)
    {
        return registers.RegisterCount + CallConventionSelector.SpillSlotCount + registers.RegisterCount
               + SearchCellCount;
    }

    /// <summary>The cells after the saved register file: mode, raising frame, restart, top and match.</summary>
    public const int SearchCellCount = 5;

    public static int ExceptionSaveBase(MemoryMap memory, RegisterLayout registers)
    {
        return memory.HeapLimitCell - ExceptionSaveCells(registers);
    }

    public static int ExceptionSaveSpillBase(MemoryMap memory, RegisterLayout registers)
    {
        return ExceptionSaveBase(memory, registers) + registers.RegisterCount;
    }

    /// <summary>Reads the first cell of the saved register file. A register's number is its index.</summary>
    public static int RaiseSaveBase(MemoryMap memory, RegisterLayout registers)
    {
        return ExceptionSaveSpillBase(memory, registers) + CallConventionSelector.SpillSlotCount;
    }

    /// <summary>Gets the cell that contains the current <c>UnwindMode</c>.</summary>
    public static int SearchModeCell(MemoryMap memory, RegisterLayout registers)
    {
        return RaiseSaveBase(memory, registers) + registers.RegisterCount;
    }

    public static int RaiseFrameCell(MemoryMap memory, RegisterLayout registers)
    {
        return SearchModeCell(memory, registers) + 1;
    }

    /// <summary>Reads the cell holding the address the second pass resumes the raising frame at.</summary>
    public static int RaiseRestartCell(MemoryMap memory, RegisterLayout registers)
    {
        return SearchModeCell(memory, registers) + 2;
    }

    /// <summary>
    ///     Reads the cell that contains where the raising frame ends. A filter's calls are placed above it.
    /// </summary>
    public static int SearchTopCell(MemoryMap memory, RegisterLayout registers)
    {
        return SearchModeCell(memory, registers) + 3;
    }

    /// <summary>Reads the cell that contains the chosen descriptor's address or zero when no clause matched.</summary>
    public static int MatchCell(MemoryMap memory, RegisterLayout registers)
    {
        return SearchModeCell(memory, registers) + 4;
    }

    /// <summary>Reads the first cell that no call frame may occupy.</summary>
    public static int FrameLimit(MemoryMap memory, RegisterLayout registers)
    {
        return ExceptionSaveBase(memory, registers);
    }

    /// <summary>Reads the cell that records the top of the frames for a collection.</summary>
    public static int FrameTopCell(MemoryMap memory, RegisterLayout registers)
    {
        return ExceptionSaveBase(memory, registers) + registers.FramePointer;
    }

    /// <summary>
    ///     Reads the cell that contains how far below <see cref="FrameLimit" /> the running state's frames must stop.
    /// </summary>
    public static int FrameGuardCell(MemoryMap memory, RegisterLayout registers)
    {
        return ExceptionSaveBase(memory, registers) + registers.Zero;
    }

    public const int OpaqueKeyOffset = 0;

    public const int FirstDispatchSlot = MemoryMap.FirstDispatchSlot;

    public const int RaiseMaskOffset = MemoryMap.RaiseMaskOffset;

    public const int CellBytes = 8;

    public const int ArrayLengthOffset = MemoryMap.ArrayLengthOffset;

    public const int ArrayElementBase = MemoryMap.ArrayElementBase;

    /// <summary>The value's offset in a boxed value laid out as <c>[opaque type key][value]</c>.</summary>
    public const int BoxedValueOffset = OpaqueKeyOffset + 1;

    public const int BoxedSize = BoxedValueOffset + 1;

    /// <summary>The pointer's offset in a typed reference laid out as <c>[pointer][type token]</c>.</summary>
    public const int TypedRefPointerOffset = 0;

    public const int TypedRefTokenOffset = TypedRefPointerOffset + 1;

    public const int TypedRefSize = TypedRefTokenOffset + 1;

    private readonly Dictionary<string, int> _offsets;

    /// <summary>Initializes a layout without a header for a struct or a class with nothing dispatched.</summary>
    public ObjectLayout(IReadOnlyList<(string Name, int Width)> fields)
    {
        HeaderSize = 0;
        _offsets = new Dictionary<string, int>(fields.Count);
        var cursor = 0;
        foreach (var (name, width) in fields)
        {
            _offsets[name] = cursor;
            cursor += width;
        }

        Size = cursor;
    }

    public ObjectLayout(IReadOnlyList<(string Name, int ByteOffset, int Width)> fields, int? declaredSizeBytes)
    {
        HeaderSize = 0;
        _offsets = new Dictionary<string, int>(fields.Count);
        var extent = 0;
        foreach (var (name, byteOffset, width) in fields)
        {
            if (byteOffset < 0 || byteOffset % CellBytes != 0)
                throw new UnsupportedIlException(null,
                    $"Field '{name}' sits at byte offset {byteOffset} and that is not a whole {CellBytes}-byte cell "
                    + "boundary. This machine's memory cannot represent a sub-cell explicit layout.");
            var cell = byteOffset / CellBytes;
            _offsets[name] = cell;
            extent = Math.Max(extent, cell + width);
        }

        if (declaredSizeBytes is { } declared && declared > 0)
            extent = Math.Max(extent, (declared + CellBytes - 1) / CellBytes);
        Size = extent;
    }

    private ObjectLayout(IReadOnlyList<(string Name, int Width)> fields, int virtualMethodCount)
    {
        // The header is the opaque key slot and one dispatch slot per virtual method. A field takes as many cells as
        // its type and a struct is stored inline.
        HeaderSize = FirstDispatchSlot + virtualMethodCount;

        _offsets = new Dictionary<string, int>(fields.Count);
        var cursor = HeaderSize;
        foreach (var (name, width) in fields)
        {
            _offsets[name] = cursor;
            cursor += width;
        }

        Size = cursor;
    }

    /// <summary>Gets the header cells before the fields. A plain type has none.</summary>
    public int HeaderSize { get; }

    /// <summary>Gets the instance size in cells including the header.</summary>
    public int Size { get; }

    public bool IsPolymorphic => HeaderSize > 0;

    public static ObjectLayout Polymorphic(IReadOnlyList<(string Name, int Width)> fields, int virtualMethodCount)
    {
        if (virtualMethodCount < 0)
            throw new ArgumentOutOfRangeException(
                nameof(virtualMethodCount), virtualMethodCount, "A header holds no negative number of slots.");

        return new ObjectLayout(fields, virtualMethodCount);
    }

    /// <summary>
    ///     Gets the header slot that contains the code offset of virtual slot <paramref name="virtualSlot" />.
    /// </summary>
    public static int DispatchSlotOffset(int virtualSlot)
    {
        return FirstDispatchSlot + virtualSlot;
    }

    /// <summary>Gets a field's cell offset from an instance's base address. The offset includes the header.</summary>
    public int FieldOffset(string field)
    {
        return _offsets.TryGetValue(field, out var offset)
            ? offset
            : throw new KeyNotFoundException($"'{field}' is not a field of this layout.");
    }

    public static long OpaqueKeyFor(int typeId, ulong seed)
    {
        return Describing.OpaqueKeyDescription.For(typeId, seed);
    }
}
