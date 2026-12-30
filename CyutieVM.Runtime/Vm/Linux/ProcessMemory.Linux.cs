using Microsoft.Win32.SafeHandles;

namespace CyutieVM.Core.Vm;

public sealed partial class ProcessMemory
{
    private const string Listing = "/proc/self/mem";

    /// <summary>Gets the memory as the file it is on Linux.</summary>
    public SafeFileHandle Handle => _file!;
}
