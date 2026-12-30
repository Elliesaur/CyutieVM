namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Reads and writes the machine's flat memory at a computed address.</summary>
public static class Mem
{
    /// <summary>Reads the cell at an address.</summary>
    /// <param name="address">The cell's address.</param>
    /// <returns>The value in the cell.</returns>
    /// <exception cref="NotSupportedException">Occurs whenever this is reached as ordinary IL.</exception>
    public static long Peek(long address)
    {
        throw new NotSupportedException(
            $"Mem.Peek({address}) ran as ordinary IL because the method calling it was not virtualized. There is no "
            + "machine memory to address here.");
    }

    /// <summary>Writes the cell at an address.</summary>
    /// <param name="address">The cell's address.</param>
    /// <param name="value">The value to store.</param>
    /// <exception cref="NotSupportedException">Occurs whenever this is reached as ordinary IL.</exception>
    public static void Poke(long address, long value)
    {
        throw new NotSupportedException(
            $"Mem.Poke({address}, {value}) ran as ordinary IL because the method calling it was not virtualized. There "
            + "is no machine memory to address here.");
    }
}
