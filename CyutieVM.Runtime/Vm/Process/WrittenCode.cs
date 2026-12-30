using System.Diagnostics;

namespace CyutieVM.Core.Vm;

/// <summary>Finds where somebody wrote over code the runtime compiled.</summary>
public static class WrittenCode
{
    /// <summary>The inverse of the share of time that goes into looking.</summary>
    private const int Part = 16;

    /// <summary>The shortest and longest pause in milliseconds between looks while the program rests.</summary>
    private const int Shortest = 20;
    private const int Longest = 320;

    private static Dictionary<long, SeenHeap>? _heaps;

    private static Timer? _timer;

    /// <summary>The address of the runtime object that leads to its heaps or zero until it is found.</summary>
    private static long _holder;

    /// <summary>The earliest timestamp of the next look and the duration of the last one.</summary>
    private static long _next;
    private static long _spent;

    /// <summary>When the program last began to rest.</summary>
    private static long _rested;

    private static int _pause;

    /// <summary>Whether another look is about to come.</summary>
    private static bool _isWaiting;

    /// <summary>Stays true after overwritten code has been put back.</summary>
    private static bool _isChanged;

    /// <summary>Determines whether code was written over since the first look.</summary>
    /// <param name="memory">The memory of the process.</param>
    /// <param name="holder">Where the object of the runtime is that leads to the heaps.</param>
    /// <param name="heaps">Where each heap starts and where the next code in it will be.</param>
    public static bool IsChanged(ProcessMemory memory, long holder, List<(long Start, long End, long Marks)> heaps)
    {
        Volatile.Write(ref _holder, holder);
        if (LeftToNext() == 0) Compare(memory, heaps, Stopwatch.GetTimestamp());

        return Volatile.Read(ref _isChanged);
    }

    /// <summary>Looks before the program rests. It keeps looking while the runtime still adds code.</summary>
    public static void Rest()
    {
        if (Volatile.Read(ref _holder) == 0) return;

        Volatile.Write(ref _rested, Stopwatch.GetTimestamp());
        LookNow(LeftToNext());
    }

    /// <summary>
    ///     Looks before the program goes on after a rest. A long rest allows an immediate look even if one ran
    ///     meanwhile.
    /// </summary>
    public static void Resume()
    {
        if (Volatile.Read(ref _holder) == 0) return;

        var rested = Stopwatch.GetTimestamp() - Volatile.Read(ref _rested);
        LookNow(rested > Part * Volatile.Read(ref _spent) ? 0 : LeftToNext());
    }

    private static void LookNow(int left)
    {
        if (left == 0) Look();
        else if (Volatile.Read(ref _isWaiting)) return;

        _pause = Shortest;
        Wait(Math.Max(left, Shortest));
    }

    private static void Wait(int pause)
    {
        Volatile.Write(ref _isWaiting, true);
        var timer = _timer ?? Interlocked.CompareExchange(ref _timer, new Timer(LookAgain), null) ?? _timer;
        timer.Change(pause, Timeout.Infinite);
    }

    private static void LookAgain(object? state)
    {
        Volatile.Write(ref _isWaiting, false);
        _pause *= 2;
        Look();
        if (_pause <= Longest) Wait(Math.Max(_pause, LeftToNext()));
    }

    private static void Look()
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var memory = new ProcessMemory();
            var maps = new ProcessMaps();
            var pages = new MemoryPages(maps, memory);
            var holder = new long[CodeHeaps.Searched];
            if (pages.Fill(_holder, holder)) Compare(memory, new CodeHeaps(maps, pages, memory).List(holder), started);
        }
        catch (IOException)
        {
            // Memory that cannot be read is found by the look for the compiler.
        }
        catch (UnauthorizedAccessException)
        {
            // The same goes for memory that may not be read.
        }
    }

    private static void Compare(ProcessMemory memory, List<(long Start, long End, long Marks)> heaps, long started)
    {
        var known = _heaps ?? Interlocked.CompareExchange(ref _heaps, [], null) ?? _heaps;
        lock (known)
        {
            foreach (var (start, end, marks) in heaps)
            {
                if (!known.TryGetValue(start, out var seen)) known.Add(start, seen = new SeenHeap());

                var count = seen.Count;
                if (seen.IsWrittenOver(memory, start, end, marks)) Volatile.Write(ref _isChanged, true);
                if (seen.Count > count) _pause = Shortest;
            }

            var ended = Stopwatch.GetTimestamp();
            Volatile.Write(ref _spent, ended - started);
            Volatile.Write(ref _next, ended + Part * (ended - started));
        }
    }

    // Returns the milliseconds until the next look is allowed or zero if one is allowed now.
    private static int LeftToNext()
    {
        var left = Volatile.Read(ref _next) - Stopwatch.GetTimestamp();

        return left <= 0 ? 0 : (int)(left * 1000 / Stopwatch.Frequency) + 1;
    }
}
