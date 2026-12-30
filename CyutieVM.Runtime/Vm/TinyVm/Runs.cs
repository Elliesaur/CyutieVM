namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>
///     Makes host calls that pass a run of cells. The run is read from the caller's memory before the call and written
///     back after it.
/// </summary>
public static class Runs
{
    /// <summary>Makes one host call and passes a run if it takes one.</summary>
    /// <param name="port">The boundary. It is typed as an object to keep types out of a shape's signature.</param>
    /// <param name="index">The index of the host call.</param>
    /// <param name="registers">The caller's masked register file.</param>
    /// <param name="band">The cloaked shared memory band.</param>
    /// <param name="frame">The caller's own cloaked frame band.</param>
    /// <param name="key">The key both bands are cloaked under.</param>
    /// <param name="argumentBase">The register the callee's arguments start at.</param>
    /// <returns>The unmasked result of the host call.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    public static long Cross(object port, int index, long[] registers, long[] band, long[] frame,
        ulong key, int argumentBase)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
        if (registers is null) throw new ArgumentNullException(nameof(registers));
        if (band is null) throw new ArgumentNullException(nameof(band));
        if (frame is null) throw new ArgumentNullException(nameof(frame));
#endif

        var boundary = (Port)port;

        // A collected heap handles allocation itself. Every other host call parks the calling state to let a collection
        // on another thread read its values.
        var heap = boundary.Heap;
        if (heap is not null && heap.IsAllocationCall(index)) return heap.TakeRun(registers, frame, argumentBase);

        // A host method may throw and a compiled clause accepts a mask. The mask of the exception type is put in the
        // calling frame's pending cell for the check after this host call. A type no clause accepts has no mask and a
        // fault leaving the machine is not parked.
        try
        {
            if (!boundary.PassesRun(index))
            {
                var parked = heap?.ParkState(frame);
                try
                {
                    return boundary.Invoke(index, registers, argumentBase);
                }
                finally
                {
                    heap?.UnparkState(parked);
                }
            }

            var at = boundary.ReadRegister(registers, argumentBase + boundary.Numbering.RunAddress);
            var count = (int)boundary.ReadRegister(registers, argumentBase + boundary.Numbering.RunLength);
            if (count < 0) count = 0;

            var cells = new long[count];
            if (!boundary.WritesRun(index))
                for (var i = 0; i < count; i++)
                    cells[i] = Peek(band, frame, key, at + i);

            long answer;
            var holding = heap?.ParkState(frame);
            try
            {
                answer = boundary.InvokeRun(index, registers, argumentBase, cells);
            }
            finally
            {
                heap?.UnparkState(holding);
            }

            if (boundary.WritesRun(index))
                for (var i = 0; i < count; i++)
                    Poke(band, frame, key, at + i, cells[i]);

            return answer;
        }
        catch (Exception raised) when (index != boundary.Numbering.MakeException
                                       && boundary.RaiseMaskFor(raised) is { } mask)
        {
            var base_ = boundary.ReadRegister(registers, boundary.FramePointer);
            Poke(band, frame, key, base_ + MemoryMap.PendingExceptionOffset, mask);

            // The handle is for a clause that binds the exception variable.
            Poke(band, frame, key, base_ + MemoryMap.PendingExceptionObjectOffset, boundary.Intern(raised));

            return 0;
        }
    }

    /// <summary>Makes one host call for a caller that has its arguments as plain values.</summary>
    /// <param name="port">The boundary. It is typed as an object to keep types out of a shape's signature.</param>
    /// <param name="index">The index of the host call.</param>
    /// <param name="words">The unmasked arguments of the host call in order.</param>
    /// <param name="band">The cloaked shared memory band.</param>
    /// <param name="frame">The caller's own cloaked frame band.</param>
    /// <param name="key">The key both bands are cloaked under.</param>
    /// <returns>The unmasked result of the host call.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either reference argument is <c>null</c>.</exception>
    public static long CrossWords(
        object port, int index, long[] words, long[] band, long[] frame, ulong key)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
        if (words is null) throw new ArgumentNullException(nameof(words));
#endif

        var boundary = (Port)port;
        var registers = boundary.CreateRegisters();
        for (var i = 0; i < words.Length; i++) boundary.WriteRegister(registers, i, words[i]);

        return Cross(port, index, registers, band, frame, key, 0);
    }

    /// <summary>Reads one cell unmasked.</summary>
    /// <param name="band">The cloaked shared memory band.</param>
    /// <param name="frame">The cloaked frame band.</param>
    /// <param name="key">The key both are cloaked under.</param>
    /// <param name="at">The cell's address.</param>
    /// <returns>The value of the cell.</returns>
    public static long Peek(long[] band, long[] frame, ulong key, long at)
    {
        return (at < frame.Length ? frame[at] : band[at]) ^ Key.MaskCell(key, at);
    }

    /// <summary>Masks a value and writes it to one cell.</summary>
    /// <param name="band">The cloaked shared memory band.</param>
    /// <param name="frame">The cloaked frame band.</param>
    /// <param name="key">The key both are cloaked under.</param>
    /// <param name="at">The cell's address.</param>
    /// <param name="value">The value to hold.</param>
    public static void Poke(long[] band, long[] frame, ulong key, long at, long value)
    {
        if (at < frame.Length) frame[at] = value ^ Key.MaskCell(key, at);
        else band[at] = value ^ Key.MaskCell(key, at);
    }
}
