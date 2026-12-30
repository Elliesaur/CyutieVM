namespace CyutieVM.Core.Vm.Heap;

/// <summary>Allocates runs of one heap from free lists and frees every run that nothing reaches.</summary>
public sealed class CollectedHeap
{
    /// <summary>The layout of a run in which no position holds a reference.</summary>
    public const long NoReferences = 0;

    /// <summary>The layout of a run in which any position may hold a reference.</summary>
    public const long AllPositions = 1;

    /// <summary>The layout of an array of references whose positions past the length all hold one.</summary>
    public const long ReferenceElements = 2;

    /// <summary>
    ///     The bit that marks a layout as a mask where bit <c>i</c> is set if position <c>i</c> holds a reference.
    /// </summary>
    public const long MaskFlag = 1L << 31;

    /// <summary>How many positions a mask describes individually.</summary>
    public const int MaskPositions = 30;

    /// <summary>Where a request's layout begins in the 64-bit value that holds the request.</summary>
    public const int LayoutShift = 32;

    /// <summary>The widest run kept in a list of runs of its own length.</summary>
    private const int MaxExactLength = 32;

    /// <summary>The list that holds every run wider than <see cref="MaxExactLength" />.</summary>
    private const int WideList = 0;

    private const int None = -1;

    /// <summary>The number of tables with an entry for every position the frontier has reached.</summary>
    public const int Tables = 5;

    /// <summary>How many positions each table covers before the frontier moves.</summary>
    public const int FirstTableSize = 4096;

    /// <summary>The fewest positions the frontier may move on by between two collections.</summary>
    private const int MinFrontierStep = 1 << 20;

    /// <summary>The first position of an array past its length.</summary>
    private const int ArrayElementBase = MemoryMap.ArrayElementBase;

    private const long LengthMask = (1L << LayoutShift) - 1;

    private readonly long _from;
    private readonly int _cells;
    private readonly int[] _heads = new int[MaxExactLength + 1];
    private int[] _owner;
    private int[] _length;
    private int[] _layout;
    private int[] _next;
    private bool[] _marked;
    private int[] _pending = new int[256];
    private int[] _cleared = new int[64];
    private long[] _pinned = new long[16];
    private HeapState?[] _states = new HeapState?[8];
    private int _pendingCount;
    private int _clearedCount;
    private int _clearing;
    private int _clearingAt;
    private int _stateCount;
    private int _top;
    private int _laid;
    private int _unwrittenFrom;
    private int _unwrittenTo;
    private long _room = MinFrontierStep;
    private bool _swept;
    private int _collecting;
    private int _run;
    private int _cursor;
    private int _end;

    /// <summary>The managed thread that holds the gate. Zero means none.</summary>
    private int _gateHolder;

    private int _gateDepth;

    /// <summary>Whether a thread is reading or changing the addresses kept for the host.</summary>
    private int _pinLocked;

    private int _pinnedCount;

    /// <summary>Opens a heap over the positions from one address up to another.</summary>
    /// <param name="from">The first position a run may take.</param>
    /// <param name="limit">The first position no run may take.</param>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when the heap holds no position or too many.</exception>
    public CollectedHeap(long from, long limit)
    {
#if VMGUARDS
        if (from < 0)
            throw new ArgumentOutOfRangeException(nameof(from), from, "A heap opens at nothing or past it.");
        if (limit <= from || limit - from > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "A heap holds at least one position.");
#endif

        _from = from;
        _cells = (int)(limit - from);
        Limit = limit;
        var first = Math.Min(_cells, FirstTableSize);
        _owner = new int[first];
        _length = new int[first];
        _layout = new int[first];
        _next = new int[first];
        _marked = new bool[first];
        Fill(_heads, None, 0, _heads.Length);
    }

    /// <summary>Gets the first position no run may take. An allocation the heap cannot serve returns it.</summary>
    public long Limit { get; }

    /// <summary>Gets how many states are registered.</summary>
    public int StateCount => _stateCount;

    internal bool IsCollecting => Volatile.Read(ref _collecting) != 0;

    /// <summary>Takes the gate and parks the state while waiting.</summary>
    /// <param name="own">The state of the calling thread. It is <c>null</c> where entries share one block.</param>
    public void Enter(HeapState? own)
    {
        own?.Park();
        AcquireGate();
        own?.MarkRunning();
    }

    /// <summary>Ends any collection under way and releases the gate.</summary>
    public void Leave()
    {
        Volatile.Write(ref _collecting, 0);
        ReleaseGate();
    }

    /// <summary>Takes a run of positions and returns its first position or <c>-1</c> if no run is free.</summary>
    /// <param name="asked">The run's length and its layout. A run of length zero takes one position.</param>
    /// <returns>The run's first position or <c>-1</c>.</returns>
    public long Take(long asked)
    {
        _unwrittenFrom = 0;
        _unwrittenTo = 0;
        var cells = asked & LengthMask;
        if (cells < 1) cells = 1;
        if (cells > _cells) return None;

        var length = (int)cells;
        var at = FindFreeRun(length);
        if (at == None)
        {
            if (length > _cells - _top) return None;
            if (length > _room && !_swept) return None;

            _room = length > _room ? 0 : _room - length;
            _swept = false;

            at = _top;
            _top += length;
            GrowTables(_top);
            if (_top > _laid)
            {
                _unwrittenFrom = at > _laid ? at : _laid;
                _unwrittenTo = _top;
                _laid = _top;
            }
        }

        _length[at] = length;
        _layout[at] = (int)((ulong)asked >> LayoutShift);
        Fill(_owner, at + 1, at, length);

        return _from + at;
    }

    /// <summary>Returns the first position the last <see cref="Take" /> reached that nothing has written.</summary>
    /// <returns>
    ///     The start of a range to be written as nothing. The range is empty if the start equals
    ///     <see cref="UnwrittenTo" />.
    /// </returns>
    public long UnwrittenFrom()
    {
        return _from + _unwrittenFrom;
    }

    /// <summary>Returns the end of the unwritten range that the last <see cref="Take" /> reached.</summary>
    /// <returns>The first position past the range <see cref="UnwrittenFrom" /> begins.</returns>
    public long UnwrittenTo()
    {
        return _from + _unwrittenTo;
    }

    /// <summary>Opens a collection once every other state is parked.</summary>
    /// <param name="own">The state of the collecting thread. It is not waited on.</param>
    public void BeginCollection(HeapState? own)
    {
        Volatile.Write(ref _collecting, 1);
        Interlocked.MemoryBarrier();
        for (var at = 0; at < _stateCount; at++)
        {
            var current = _states[at]!;
            if (ReferenceEquals(current, own)) continue;

            while (!current.IsParked) Thread.Yield();
        }

        Clear(_marked, _top);
        _pendingCount = 0;
        _run = 0;
        _cursor = 0;
        _end = 0;

        AcquirePinLock();
        try
        {
            for (var at = 0; at < _pinnedCount; at++) MarkWord(_pinned[at]);
        }
        finally
        {
            ReleasePinLock();
        }
    }

    /// <summary>Marks the run that a word refers to if there is one.</summary>
    /// <param name="word">A word a root or a reached run holds.</param>
    public void MarkWord(long word)
    {
        var offset = word - _from;
        if (offset < 0 || offset >= _top) return;

        MarkOwner(_owner[offset]);
    }

    /// <summary>Marks the run a root word refers to and the run that the word is one past the end of.</summary>
    /// <param name="word">A word a root holds.</param>
    public void MarkRoot(long word)
    {
        var offset = word - _from;
        if (offset < 0 || offset > _top) return;

        if (offset < _top) MarkOwner(_owner[offset]);
        if (offset > 0) MarkOwner(_owner[offset - 1]);
    }

    /// <summary>Returns the next position whose word the collection reads or <c>-1</c> after the last one.</summary>
    /// <returns>A position in a reached run that may hold a reference according to its layout or <c>-1</c>.</returns>
    public long Next()
    {
        while (true)
        {
            while (_cursor < _end)
            {
                var at = _cursor++;
                if (MayHoldReference(_layout[_run], at - _run)) return _from + at;
            }

            if (_pendingCount == 0) return None;

            _run = _pending[--_pendingCount];
            _cursor = _run;
            _end = _layout[_run] == NoReferences ? _run : _run + _length[_run];
        }
    }

    /// <summary>Frees every run that nothing reached and rebuilds the lists of free runs.</summary>
    public void Sweep()
    {
        _clearedCount = 0;
        _clearing = 0;
        _clearingAt = 0;
        Fill(_heads, None, 0, _heads.Length);

        long kept = 0;
        var free = None;
        var at = 0;
        while (at < _top)
        {
            var length = _length[at];
            if (_owner[at] != 0 && !_marked[at])
            {
                Fill(_owner, 0, at, length);
                AddClearedRun(at, length);
            }

            if (_owner[at] == 0)
            {
                if (free == None) free = at;
            }
            else
            {
                kept += length;
                if (free != None)
                {
                    AddFreeRun(free, at - free);
                    free = None;
                }
            }

            at += length;
        }

        if (free != None) _top = free;

        _room = kept > MinFrontierStep ? kept : MinFrontierStep;
        _swept = true;
    }

    /// <summary>Returns the next position the sweep freed or <c>-1</c> after the last one.</summary>
    /// <returns>A position to be written as meaning nothing or <c>-1</c>.</returns>
    public long NextCleared()
    {
        while (_clearing < _clearedCount)
        {
            var from = _cleared[2 * _clearing];
            var length = _cleared[(2 * _clearing) + 1];
            if (_clearingAt < length) return _from + from + _clearingAt++;

            _clearing++;
            _clearingAt = 0;
        }

        return None;
    }

    /// <summary>Keeps the run that an address refers to marked for as long as the heap exists.</summary>
    /// <param name="address">An address that represents an object the host holds.</param>
    public void Keep(long address)
    {
        AcquirePinLock();
        try
        {
            for (var at = 0; at < _pinnedCount; at++)
                if (_pinned[at] == address)
                    return;

            if (_pinnedCount == _pinned.Length) _pinned = Widen(_pinned, _pinned.Length * 2);
            _pinned[_pinnedCount++] = address;
        }
        finally
        {
            ReleasePinLock();
        }
    }

    /// <summary>Registers a block that an entry claimed and returns its running state.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The state that the block's thread parks and unparks.</returns>
    /// <exception cref="ArgumentNullException">Occurs when the block is <c>null</c>.</exception>
    public HeapState RegisterState(object block)
    {
        var current = new HeapState(this, block);
        AcquireGate();
        try
        {
            if (_stateCount == _states.Length)
            {
                var wider = new HeapState?[_stateCount * 2];
                for (var at = 0; at < _stateCount; at++) wider[at] = _states[at];
                _states = wider;
            }

            _states[_stateCount++] = current;
        }
        finally
        {
            ReleaseGate();
        }

        current.Unpark();

        return current;
    }

    /// <summary>Parks and removes the state of an entry that has returned.</summary>
    /// <param name="current">The state returned by <see cref="RegisterState" />.</param>
    /// <exception cref="ArgumentNullException">Occurs when the state is <c>null</c>.</exception>
    public void RemoveState(HeapState current)
    {
#if VMGUARDS
        if (current is null) throw new ArgumentNullException(nameof(current));
#endif

        current.Park();
        AcquireGate();
        try
        {
            for (var at = 0; at < _stateCount; at++)
            {
                if (!ReferenceEquals(_states[at], current)) continue;

                _states[at] = _states[--_stateCount];
                _states[_stateCount] = null;

                break;
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>Returns one registered state.</summary>
    /// <param name="at">Its index below <see cref="StateCount" />.</param>
    /// <returns>The state.</returns>
    public HeapState StateAt(int at)
    {
        return _states[at]!;
    }

    private static bool MayHoldReference(int layout, int offset)
    {
        if ((layout & MaskFlag) != 0)
            return ((layout >> Math.Min(offset, MaskPositions)) & 1) != 0;

        return layout switch
        {
            (int)AllPositions => true,
            (int)ReferenceElements => offset >= ArrayElementBase,
            _ => false
        };
    }

    internal void AcquireGate()
    {
        var taking = Environment.CurrentManagedThreadId;
        if (Volatile.Read(ref _gateHolder) == taking)
        {
            _gateDepth++;

            return;
        }

        while (Interlocked.CompareExchange(ref _gateHolder, taking, 0) != 0) Thread.Yield();

        _gateDepth = 1;
    }

    internal void ReleaseGate()
    {
        if (--_gateDepth == 0) Volatile.Write(ref _gateHolder, 0);
    }

    private void AcquirePinLock()
    {
        while (Interlocked.CompareExchange(ref _pinLocked, 1, 0) != 0) Thread.Yield();
    }

    private void ReleasePinLock()
    {
        Volatile.Write(ref _pinLocked, 0);
    }

    private static void Fill(int[] run, int value, int from, int count)
    {
        for (var at = from; at < from + count; at++) run[at] = value;
    }

    private static void Clear(bool[] run, int count)
    {
        for (var at = 0; at < count; at++) run[at] = false;
    }

    private static int[] Widen(int[] run, int length)
    {
        var wider = new int[length];
        for (var at = 0; at < run.Length; at++) wider[at] = run[at];

        return wider;
    }

    private static long[] Widen(long[] run, int length)
    {
        var wider = new long[length];
        for (var at = 0; at < run.Length; at++) wider[at] = run[at];

        return wider;
    }

    private static bool[] Widen(bool[] run, int length)
    {
        var wider = new bool[length];
        for (var at = 0; at < run.Length; at++) wider[at] = run[at];

        return wider;
    }

    private void GrowTables(int positions)
    {
        if (positions <= _owner.Length) return;

        long length = _owner.Length;
        while (length < positions) length *= 2;
        if (length > _cells) length = _cells;

        var wide = (int)length;
        _owner = Widen(_owner, wide);
        _length = Widen(_length, wide);
        _layout = Widen(_layout, wide);
        _next = Widen(_next, wide);
        _marked = Widen(_marked, wide);
    }

    private int FindFreeRun(int length)
    {
        if (length <= MaxExactLength && _heads[length] != None) return PopRun(length);

        for (var wider = length + 1; wider <= MaxExactLength; wider++)
            if (_heads[wider] != None)
                return SplitRun(PopRun(wider), wider, length);

        var before = None;
        for (var at = _heads[WideList]; at != None; before = at, at = _next[at])
        {
            var held = _length[at];
            if (held < length) continue;

            if (before == None) _heads[WideList] = _next[at];
            else _next[before] = _next[at];

            return SplitRun(at, held, length);
        }

        return None;
    }

    private int PopRun(int list)
    {
        var at = _heads[list];
        _heads[list] = _next[at];

        return at;
    }

    private int SplitRun(int at, int held, int length)
    {
        if (held > length) AddFreeRun(at + length, held - length);

        return at;
    }

    private void AddFreeRun(int at, int length)
    {
        _length[at] = length;
        var list = length <= MaxExactLength ? length : WideList;
        _next[at] = _heads[list];
        _heads[list] = at;
    }

    private void MarkOwner(int owner)
    {
        if (owner == 0) return;

        var at = owner - 1;
        if (_marked[at]) return;

        _marked[at] = true;
        if (_pendingCount == _pending.Length) _pending = Widen(_pending, _pending.Length * 2);
        _pending[_pendingCount++] = at;
    }

    private void AddClearedRun(int at, int length)
    {
        if (2 * (_clearedCount + 1) > _cleared.Length) _cleared = Widen(_cleared, _cleared.Length * 2);

        _cleared[2 * _clearedCount] = at;
        _cleared[(2 * _clearedCount) + 1] = length;
        _clearedCount++;
    }
}
