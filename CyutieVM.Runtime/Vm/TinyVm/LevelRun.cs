using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Heap;

namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Stores the memory and the services used by one run of a program at a level.</summary>
internal sealed class LevelRun
{
    /// <summary>The calling thread's current run or <c>null</c> outside one.</summary>
    [ThreadStatic] internal static LevelRun? ThreadRun;

    /// <summary>The running whole program at a level or <c>null</c>.</summary>
    internal static LevelRun? WholeProgram;

    /// <summary>Lets only one entry that copies a caller's cells run at a time.</summary>
    private static object? _copyGate;

    /// <summary>The depth of nested host calls. The gate is released only once for all of them.</summary>
    private int _hostCallDepth;

    internal readonly Space Space;

    /// <summary>Where the program's own band starts in the address space.</summary>
    internal readonly long Bias;

    internal readonly int Cells;

    internal readonly Port Services;

    /// <summary><c>null</c> if the program uses bump allocation in its band.</summary>
    internal readonly HeapCollector? Heap;

    internal readonly RollingBlockEncryption? Decryptor;

    internal readonly Materialiser Materialiser;

    /// <summary><c>null</c> if the program has no heap.</summary>
    internal Activation? Activation;

    /// <summary>
    ///     The variant the interpreter runs on. Each entry into the same cells creates its own state from it.
    /// </summary>
    internal ShapeRunner? ShapeRunner;

    /// <summary>Where the interpreter begins.</summary>
    internal int EntryAddress;

    /// <summary>The first cell the interpreter may not allocate into.</summary>
    internal long HeapLimit;

    /// <summary>Whether this is the run of the whole program.</summary>
    internal bool OwnsCells;

    /// <summary><c>null</c> if entries copy the cells.</summary>
    internal EntryRegions? Regions;

    internal LevelRun(
        Space space, long bias, int cells, Port services, HeapCollector? heap,
        RollingBlockEncryption? unwrapping, Materialiser reading)
    {
        Space = space;
        Bias = bias;
        Cells = cells;
        Services = services;
        Heap = heap;
        Decryptor = unwrapping;
        Materialiser = reading;
    }

    internal static object CopyGate()
    {
        Interlocked.CompareExchange(ref _copyGate, new object(), null);

        return _copyGate!;
    }

    /// <summary>
    ///     Returns the run that a call into the blob comes from or <c>null</c> if it comes from the surface.
    /// </summary>
    internal static LevelRun? Current()
    {
        return ThreadRun ?? WholeProgram;
    }

    internal bool ReleaseGate()
    {
        if (_hostCallDepth++ > 0) return false;

        if (Regions is { } regions)
        {
            regions.Release();

            return true;
        }

        if (!OwnsCells) return false;

        Monitor.Exit(CopyGate());

        return true;
    }

    internal void AcquireGate(bool parked)
    {
        _hostCallDepth--;
        if (!parked) return;

        if (Regions is { } regions) regions.Acquire(this);
        else Monitor.Enter(CopyGate());
    }

    /// <summary>Copies the save band out of the cells to let another run use them.</summary>
    internal void Stash()
    {
        if (Heap is not null && Activation is not null) Heap.Stash(Activation);
    }

    internal void Unstash()
    {
        if (Heap is not null && Activation is not null) Heap.Unstash(Activation);
    }
}
