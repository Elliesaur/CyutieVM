namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Lends images and frame regions to the entries in flight at a level and arbitrates between them.</summary>
internal sealed class EntryRegions
{
    /// <summary>How many entries may be in flight at once.</summary>
    internal const int Count = 8;

    /// <summary>The cells of the frame band each entry is lent.</summary>
    internal const int FrameCells = 1 << 15;

    private readonly object _gate = new();
    private readonly bool[] _inUse = new bool[Count];
    private readonly long _headsAt;
    private readonly int _headCells;
    private readonly long _framesAt;
    private LevelRun? _holder;

    internal EntryRegions(long headsAt, int headCells, long framesAt)
    {
        _headsAt = headsAt;
        _headCells = headCells;
        _framesAt = framesAt;
    }

    internal int Lend()
    {
        lock (_inUse)
        {
            for (var slot = 0; slot < Count; slot++)
            {
                if (_inUse[slot]) continue;

                _inUse[slot] = true;

                return slot;
            }
        }

        throw new InvalidOperationException(
            $"A level lends a frame region to at most {Count} entries of the program in flight at once.");
    }

    internal void ReturnSlot(int slot)
    {
        lock (_inUse) _inUse[slot] = false;
    }

    internal long HeadOf(int slot)
    {
        return _headsAt + ((long)slot * _headCells);
    }

    internal long FramesOf(int slot)
    {
        return _framesAt + ((long)slot * FrameCells);
    }

    /// <summary>Acquires the gate for an entry and restores the save band as the entry left it.</summary>
    internal void Acquire(LevelRun run)
    {
        Monitor.Enter(_gate);

        if (ReferenceEquals(_holder, run)) return;

        _holder?.Stash();
        run.Unstash();
        _holder = run;
    }

    internal void Release()
    {
        Monitor.Exit(_gate);
    }

    /// <summary>Stops the band being saved for an entry that has returned. The caller must hold the gate.</summary>
    internal void Forget(LevelRun run)
    {
        if (ReferenceEquals(_holder, run)) _holder = null;
    }
}
