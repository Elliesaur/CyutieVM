using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

public static unsafe partial class BreakpointWatch
{
    private const string StandardLibrary = "libc.so.6";

    private const string SystemCall = "syscall";

    /// <summary>The most threads that are handled. Each one costs time in a second process.</summary>
    private const int Most = 16;

    /// <summary>The number of times a helper that gives no answer is started.</summary>
    private const int Tries = 5;

    /// <summary>The attempts of a helper to take the thread and the polls for its answer.</summary>
    private const int Asks = 400;
    private const int Waits = 40000;

    /// <summary>The pause between two attempts in nanoseconds.</summary>
    private const long Pause = 50000;

    /// <summary>The numbers of the calls of the kernel on x64.</summary>
    private const long Sleep = 35;
    private const long Clone = 56;
    private const long Wait = 61;
    private const long Kill = 62;
    private const long Trace = 101;
    private const long Control = 157;
    private const long ThreadId = 186;
    private const long Exit = 231;

    /// <summary>What a process that traces another one asks for.</summary>
    private const long Read = 3;
    private const long Write = 6;
    private const long Leave = 17;
    private const long Take = 0x4206;
    private const long Stop = 0x4207;

    /// <summary>Where the kernel shows the registers of the breakpoints among those of a thread.</summary>
    private const long RegistersAt = 848;

    /// <summary>Allows another process to trace this one where the kernel only lets parents do so.</summary>
    private const long SetTracer = 0x59616D61;

    /// <summary>Wait options for a child of any kind that return at once.</summary>
    private const long AnyKind = 0x40000000;
    private const long AtOnce = 1;

    /// <summary>What a helper ends with.</summary>
    private const int Done = 0;
    private const int Taken = 1;
    private const int Refused = 2;

    private static long[]? _held;

    // A thread has four breakpoints. The kernel gives them to the first that asks until the thread ends.
    private static bool Holds()
    {
        if (!NativeLibrary.TryLoad(StandardLibrary, out var library)
            || !NativeLibrary.TryGetExport(library, SystemCall, out var export))
            return false;

        var call = (delegate* unmanaged<long, long, long, long, long, long, long>)export;
        var thread = call(ThreadId, 0, 0, 0, 0, 0);
        var held = _held;
        if (held is null)
        {
            Interlocked.CompareExchange(ref _held, new long[Most], null);
            held = _held;
        }

        // Each thread only writes its own number and the number never moves.
        var place = 0;
        while (place < Most && Volatile.Read(ref held[place]) != 0)
            if (Volatile.Read(ref held[place++]) == thread)
                return true;

        if (place == Most) return true;

        // Somebody who traces this process could answer for the helper.
        if (RuntimeWatch.CountTraced() > 0) return Lose();

        // The runtime compiles the helper's method here. A process of one thread cannot.
        Help(call, 0);
        for (var attempt = 0; attempt < Tries; attempt++)
        {
            var answer = Ask(call, thread);
            if (answer == Taken) return Lose();
            if (answer != Done) continue;

            while (place < Most && Interlocked.CompareExchange(ref held[place], thread, 0) != 0) place++;

            return RuntimeWatch.CountTraced() == 0 || Lose();
        }

        return false;
    }

    // A process cannot trace itself and a copy of it does the tracing. The copy has only this thread and must do
    // nothing but call the kernel.
    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
    private static int Ask(delegate* unmanaged<long, long, long, long, long, long, long> call, long thread)
    {
        var helper = call(Clone, 0, 0, 0, 0, 0);
        if (helper == 0) Help(call, thread);
        if (helper <= 0) return Refused;

        call(Control, SetTracer, helper, 0, 0, 0);
        var pause = stackalloc long[2] { 0, Pause };
        var state = 0;
        var ended = 0L;
        for (var wait = 0; wait < Waits && ended == 0; wait++)
        {
            ended = call(Wait, helper, (long)&state, AnyKind | AtOnce, 0, 0);
            if (ended == 0) call(Sleep, (long)pause, 0, 0, 0, 0);
        }

        if (ended == 0)
        {
            call(Kill, helper, 9, 0, 0, 0);
            call(Wait, helper, (long)&state, AnyKind, 0, 0);
        }

        call(Control, SetTracer, 0, 0, 0, 0);

        // The low bits say whether it exited normally and the next byte holds its exit code.
        return ended == helper && (state & 0x7F) == 0 ? state >> 8 & 0xFF : Refused;
    }

    // With a thread number of zero nothing happens. Otherwise this never returns.
    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
    private static void Help(delegate* unmanaged<long, long, long, long, long, long, long> call, long thread)
    {
        if (thread == 0) return;

        var pause = stackalloc long[2] { 0, Pause };
        var isTaken = false;
        for (var ask = 0; ask < Asks && !isTaken; ask++)
        {
            isTaken = call(Trace, Take, thread, 0, 0, 0) == 0;
            if (!isTaken) call(Sleep, (long)pause, 0, 0, 0, 0);
        }

        if (!isTaken) call(Exit, Refused, 0, 0, 0, 0);

        var state = 0;
        call(Trace, Stop, thread, 0, 0, 0);
        call(Wait, thread, (long)&state, AnyKind, 0, 0);

        // The breakpoints get an address but stay disabled to keep the thread from hitting one.
        var answer = Done;
        for (var one = 0; one < Slots; one++)
        {
            var place = RegistersAt + one * sizeof(long);
            var address = (long)pause;
            var kept = 0L;
            if (call(Trace, Write, thread, place, address, 0) != 0
                || call(Trace, Read, thread, place, (long)&kept, 0) != 0 || kept != address)
                answer = Taken;
        }

        call(Trace, Leave, thread, 0, 0, 0);
        call(Exit, answer, 0, 0, 0, 0);
    }
}
