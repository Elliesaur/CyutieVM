using CyutieVM.Core.Vm.TinyVm;
namespace CyutieVM.Core.Vm;

/// <summary>Describes how a program's flat memory is divided and derives opaque type keys.</summary>
public sealed class MemoryMap
{
    /// <summary>The header cell that holds the code offset of the first virtual slot.</summary>
    public const int FirstDispatchSlot = 2;

    /// <summary>The header cell that holds the mask used when an object is raised.</summary>
    public const int RaiseMaskOffset = 1;

    /// <summary>Gets the header cell that holds the code offset of a virtual slot.</summary>
    /// <param name="virtualSlot">The virtual slot index.</param>
    /// <returns>The cell offset from the object's address.</returns>
    public static int DispatchSlotOffset(int virtualSlot)
    {
        return FirstDispatchSlot + virtualSlot;
    }

    /// <summary>The cell that holds an array's length.</summary>
    // An array leaves its first cell at zero. No type's tag is zero and a type test never matches an array against a
    // class.
    public const int ArrayLengthOffset = 1;

    /// <summary>The offset of the first array element.</summary>
    public const int ArrayElementBase = ArrayLengthOffset + 1;

    /// <summary>The frame cell where a faulting callee records the exception being unwound. Zero means none.</summary>
    public const int PendingExceptionOffset = 0;

    /// <summary>The frame cell after <see cref="PendingExceptionOffset" /> that holds the exception object.</summary>
    public const int PendingExceptionObjectOffset = 1;

    /// <summary>The frame-relative cell that holds the value this frame was entered with.</summary>
    public const int PathValueOffset = 2;

    /// <summary>The number of heap cells above the frame band for a program with no static fields.</summary>
    private const int HeapCells = 4096;

    private MemoryMap(int frameCeiling)
    {
#if VMGUARDS
        if (frameCeiling < 4) throw new ArgumentOutOfRangeException(nameof(frameCeiling));
#endif

        FrameCeiling = frameCeiling;
    }

    /// <summary>Gets the geometry for builds whose engine keeps no call frames in this memory.</summary>
    public static MemoryMap Canonical { get; } = new(4096);

    /// <summary>Gets the geometry in which the interpreter keeps its call frames.</summary>
    public static MemoryMap ForInterpreter { get; } = new(1 << 20);

    /// <summary>Gets the fixed top of the reserved call frame region.</summary>
    public int FrameCeiling { get; }

    /// <summary>Gets the cell at the top of the frame band that holds this thread's allocation cursor.</summary>
    public int HeapCursorCell => FrameCeiling - 1;

    /// <summary>Gets the cell that holds the first address after this thread's heap run.</summary>
    public int HeapLimitCell => HeapCursorCell - 1;

    /// <summary>Gets the cell that holds the base of the image run by the next level down.</summary>
    public int ImageRootCell => HeapLimitCell - 1;

    /// <summary>
    ///     Gets the cell that the bump allocator uses as the heap top in a program without static fields.
    /// </summary>
    public int BumpPointerAddress => FrameCeiling;

    /// <summary>Gets the first allocatable heap cell.</summary>
    public int HeapBase => BumpPointerAddress + 1;

    /// <summary>Gets the total number of cells including frames for a program with no static fields.</summary>
    public int DefaultCells => FrameCeiling + HeapCells;

    /// <summary>Returns the memory geometry for a build.</summary>
    /// <param name="buildSeed">The build seed.</param>
    /// <returns>The geometry for the build.</returns>
    public static MemoryMap FromSeed(ulong buildSeed)
    {
        return ForInterpreter;
    }

    /// <summary>Derives the opaque key for a type from its whole-program id and the build seed.</summary>
    /// <param name="typeId">The type's whole-program id.</param>
    /// <param name="seed">The build seed.</param>
    /// <returns>The key. It is always odd and never zero.</returns>
    public static long OpaqueKeyFor(int typeId, ulong seed)
    {
        var z = (seed * Key.Step(seed)) + (unchecked((ulong)typeId) * 0xB360223973DB41E5UL) + 0xB350292AE0CE81DBUL;
        z = (z ^ (z >> 31)) * Key.First(seed);
        z = (z ^ (z >> 29)) * Key.Second(seed);
        z ^= z >> 32;
        return unchecked((long)(z | 1));
    }
}
