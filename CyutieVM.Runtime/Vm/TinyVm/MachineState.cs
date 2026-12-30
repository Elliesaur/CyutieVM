namespace CyutieVM.Core.Vm.TinyVm;

internal sealed class MachineState
{
    internal readonly long[] frames;
    internal readonly long[] band;

    // Each state has its own decrypt buffer because threads that share one would read each other's bytes as
    // instructions.
    internal byte[]? plain;

    // A region entered again under the same key decrypts to the same bytes. Its lanes are then still valid.
    internal bool[]? regionLoaded;

    internal ulong[]? entryKeys;

    internal ulong[]? exitKeys;

    // A secret can bind a region's key while the program runs. Lanes written under an older binding count are
    // discarded.
    internal int bindCount;
    internal readonly long[] registers;

    // Each state has its own lanes because threads that share them would decode each other's bytes as instructions.
    internal long[]? words;
    internal int[]? destinationOffsets;
    internal long[]? destinationLiterals;
    internal ulong rollingKey;
    internal bool seeded;

    // The end of this state's heap run. Zero in a variant's first state because it has the whole heap.
    internal long runEnd;
    internal int[]? sourceOffsets;
    internal long[]? sourceLiterals;

    private readonly ulong _step;

    private readonly ulong _first;

    internal MachineState(long[] b, ulong k, MemoryMap memory, RegisterLayout registers)
    {
        // Derived once because every cell access needs them.
        _step = Key.Step(k);
        _first = Key.First(k);
        this.registers = new long[registers.RegisterCount];
        band = b;
        frames = new long[memory.FrameCeiling];

        // Each frame cell starts as the mask of zero for its address.
        for (var n = 0; n < frames.Length; n++) frames[n] = Key.MaskCell(k, n, _step, _first);
    }

    // The band is indexed by the full address and its part below the ceiling is never read. Cells from room up to text
    // are left for the heap to zero through ZeroCells.
    internal static long[] CreateBand(int c, ulong k, int ceiling, long room, long text)
    {
        var b = new long[c];
        var step = Key.Step(k);
        var first = Key.First(k);
        var end = Math.Min(room, c);
        for (var n = ceiling; n < end; n++) b[n] = Key.MaskCell(k, n, step, first);
        for (var n = Math.Max(text, end); n < b.Length; n++) b[n] = Key.MaskCell(k, n, step, first);

        return b;
    }

    internal void ZeroCells(long from, long to, ulong k)
    {
        for (var at = from; at < to; at++) band[at] = Key.MaskCell(k, at, _step, _first);
    }

    internal void AllocateLanes(int words)
    {
        if (this.words is not null) return;

        this.words = new long[words];
        destinationOffsets = new int[words];
        sourceOffsets = new int[words];
        destinationLiterals = new long[words];
        sourceLiterals = new long[words];
    }

    // The four unsealed lanes are copied once for each state. Lanes left at zero would run every operand as register
    // zero.
    internal void CopyLanes(int[] d, int[] f, long[] dl, long[] sl)
    {
        if (seeded) return;

        seeded = true;
        Array.Copy(d, destinationOffsets!, destinationOffsets!.Length);
        Array.Copy(f, sourceOffsets!, sourceOffsets!.Length);
        Array.Copy(dl, destinationLiterals!, destinationLiterals!.Length);
        Array.Copy(sl, sourceLiterals!, sourceLiterals!.Length);
    }

    internal long Load(long at, ulong k)
    {
#if VMGUARDS
        Addressable(at, "read");
#endif
        return (at < frames.Length ? frames[at] : band[at]) ^ Key.MaskCell(k, at, _step, _first);
    }

    internal void Store(long at, long v, ulong k)
    {
#if VMGUARDS
        Addressable(at, "write");
#endif
        if (at < frames.Length) frames[at] = v ^ Key.MaskCell(k, at, _step, _first);
        else band[at] = v ^ Key.MaskCell(k, at, _step, _first);
    }

#if VMGUARDS
    // An address past the cells would fault inside an array without naming the address or the side.
    private void Addressable(long at, string side)
    {
        if (at < 0)
            throw new IndexOutOfRangeException(
                $"A {side} addressed cell {at} below the frame band's base.");

        if (at >= fr.Length && at >= m.Length)
            throw new IndexOutOfRangeException(
                $"A {side} addressed cell {at} past the machine's memory. This program was given "
                + $"{m.Length} cells with a frame band of {fr.Length}.");
    }
#endif
}
