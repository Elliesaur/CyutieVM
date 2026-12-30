namespace CyutieVM.Core.Vm;

/// <summary>
///     Looks for processor breakpoints that somebody uses to watch a thread. On Linux it also claims all of them.
/// </summary>
public static unsafe partial class BreakpointWatch
{
    /// <summary>The breakpoints a thread has.</summary>
    private const int Slots = 4;

    /// <summary>Stays true once a watcher has been found.</summary>
    private static bool _isTaken;

    /// <summary>Looks for breakpoints that somebody else set on the calling thread.</summary>
    public static ulong Breakpoints(ulong hash)
    {
        if (Volatile.Read(ref _isTaken)) return Mix(hash, 1);

        var isAlone = OperatingSystem.IsWindows() ? AreFree() : Holds();

        return Mix(hash, isAlone ? 0UL : 1);
    }

    // Each place that looks has its own copy of this class and its own hash here.
    private static ulong Mix(ulong hash, ulong value)
    {
        hash = unchecked((hash ^ value) * 0xD6E8FEB86659FD93UL);

        return hash ^ (hash >> 29);
    }

    private static bool Lose()
    {
        Volatile.Write(ref _isTaken, true);

        return false;
    }
}
