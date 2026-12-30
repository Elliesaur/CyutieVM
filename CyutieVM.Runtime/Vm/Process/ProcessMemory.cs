using Microsoft.Win32.SafeHandles;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Represents the memory of this process as the system reads it. Reading unmapped memory fails without ending the
///     process.
/// </summary>
public sealed partial class ProcessMemory : IDisposable
{
    private readonly SafeFileHandle? _file;
    private readonly nint _reads;

    /// <summary>Opens the memory.</summary>
    /// <exception cref="IOException">Occurs when the system does not let this process read it.</exception>
    public ProcessMemory()
    {
        if (OperatingSystem.IsWindows()) _reads = WindowsFunctions.Find(Reads);
        else _file = File.OpenHandle(Listing, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    /// <summary>Fills a span with the bytes at an address and returns how many were read.</summary>
    /// <exception cref="IOException">Occurs when none of them can be read.</exception>
    public int Read(Span<byte> into, long at)
    {
        return OperatingSystem.IsWindows() ? Ask(into, at) : RandomAccess.Read(_file!, into, at);
    }

    void IDisposable.Dispose()
    {
        _file?.Dispose();
    }
}
