using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>Picks which copy of a range a program goes through. It is copied into the program.</summary>
internal static class PathRoutine
{
    /// <summary>The last number. It is zero until the first call.</summary>
    internal static long Path;

    /// <summary>Returns a random number below <paramref name="count" />.</summary>
    public static int Next(int count)
    {
        var path = Path;
        if (path == 0) path = RunValue.Read();

        // Threads may race here. Every number is a right one.
        path = unchecked(path * Factor() + 1);
        Path = path;

        return (int)((((ulong)path >> 33) * (ulong)count) >> 31);
    }

    private static long Factor()
    {
        return 5;
    }
}
