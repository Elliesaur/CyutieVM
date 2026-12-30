namespace CyutieVM.Core.Vm;

public sealed unsafe partial class ProcessMemory
{
    private const string Reads = "ReadProcessMemory";

    /// <summary>The pseudo handle of this process.</summary>
    private const nint Own = -1;

    private int Ask(Span<byte> into, long at)
    {
        nint read = 0;
        var asks = (delegate* unmanaged<nint, long, byte*, nint, nint*, int>)_reads;
        fixed (byte* held = into) asks(Own, at, held, into.Length, &read);

        return read > 0 ? (int)read : throw new IOException();
    }
}
