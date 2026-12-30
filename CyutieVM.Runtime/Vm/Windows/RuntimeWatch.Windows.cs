namespace CyutieVM.Core.Vm;

public static unsafe partial class RuntimeWatch
{
    private const string AsksForDebugger = "CheckRemoteDebuggerPresent";

    /// <summary>The pseudo handle of this process.</summary>
    private const nint Own = -1;

    /// <summary>A part that is in the path of every library of Windows.</summary>
    private const string OfWindows = @"\Windows\";

    // A debugger need not be one of .NET.
    private static bool IsDebugged()
    {
        var isPresent = 0;
        var asks = (delegate* unmanaged<nint, int*, int>)WindowsFunctions.Find(AsksForDebugger);

        return asks(Own, &isPresent) == 0 || isPresent != 0;
    }

    // Only libraries unknown to the loader count because virus scanners put unnamed memory into every process. Windows
    // libraries are excluded because Windows opens its own that way to read their texts.
    private static bool IsUnlisted(ProcessMaps maps, int piece)
    {
        var name = maps.NameOf(piece);

        return ProcessMaps.IsFile(name) && !ProcessMaps.IsOnDisk(name)
                                        && name.IndexOf(OfWindows, StringComparison.OrdinalIgnoreCase) < 0;
    }
}
