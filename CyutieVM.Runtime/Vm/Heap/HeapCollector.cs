using System.Collections.Concurrent;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Vm.Heap;

/// <summary>Collects the heap of one variant with the registers and frames of running states as roots.</summary>
internal sealed class HeapCollector
{
    private readonly ConcurrentDictionary<long[], HeapState> _states = new(ReferenceEqualityComparer.Instance);
    private readonly int _hostCall;
    private readonly int _saveBase;
    private readonly int _saveCells;
    private CollectedHeap? _heap;
    private readonly object _activations = new();
    private Activation?[] _runStack = new Activation?[4];
    private int _count;
    private bool _variantBase;
    private Port? _port;
    private ShapeRunner? _runner;
    private ulong _seed;
    private long _statics;
    private long _break;
    private long _frameTop;

    internal HeapCollector(int cells, int hostCall, int saveBase, int saveCells, bool lays)
    {
#if VMGUARDS
        if (cells < 1) throw new ArgumentOutOfRangeException(nameof(cells));
        if (saveBase < 0) throw new ArgumentOutOfRangeException(nameof(saveBase));
        if (saveCells < 0) throw new ArgumentOutOfRangeException(nameof(saveCells));
#endif

        Cells = cells;
        _hostCall = hostCall;
        _saveBase = saveBase;
        _saveCells = saveCells;
        PlacesRuns = lays;
    }

    /// <summary>Gets how many cells the heap adds to the memory of a variant.</summary>
    internal int Cells { get; }

    /// <summary>Gets whether the heap writes each run into cells the variant left unwritten.</summary>
    internal bool PlacesRuns { get; }

    /// <summary>Opens the heap over the cells of one variant between the program break and the text.</summary>
    internal void Open(ShapeRunner variant, Port port, long ceiling, long from, long limit, ulong seed)
    {
#if VMGUARDS
        if (variant is null) throw new ArgumentNullException(nameof(variant));
#endif

        Begin(variant.AddressSpace, 0, port, ceiling, from, limit, seed);
        _variantBase = true;
        _runner = PlacesRuns ? variant : null;
    }

    /// <summary>Opens the heap for a program placed as an image in an interpreter's memory.</summary>
    internal Activation OpenAtLevel(Space space, long bias, Port port, long ceiling, long from, long limit, ulong seed)
    {
        var opened = Begin(space, bias, port, ceiling, from, limit, seed);
        _variantBase = false;

        return opened;
    }

    /// <summary>
    ///     Points the heap at the cells of a level entered from the running program. <see cref="EndRun" /> ends the
    ///     returned run.
    /// </summary>
    internal Activation Lend(Space space, long bias)
    {
#if VMGUARDS
        if (space is null) throw new ArgumentNullException(nameof(space));
#endif

        return Push(new Activation(space, bias, 0, _saveBase));
    }

    /// <summary>Adds a run with its own frame region as a root over the cells the heap already reads.</summary>
    internal Activation JoinRun(Space space, long bias, long first, long limit)
    {
#if VMGUARDS
        if (space is null) throw new ArgumentNullException(nameof(space));
#endif

        return Push(new Activation(space, bias, first, limit));
    }

    internal void EndRun(Activation activation)
    {
#if VMGUARDS
        if (activation is null) throw new ArgumentNullException(nameof(activation));
#endif

        lock (_activations)
        {
            for (var at = 0; at < _count; at++)
            {
                if (!ReferenceEquals(_runStack[at], activation)) continue;

                _count--;
                for (var next = at; next < _count; next++) _runStack[next] = _runStack[next + 1];

                _runStack[_count] = null;

                break;
            }
        }

        activation.Registers = null;
        activation.SavedBand = null;
    }

    internal void SetRegisters(Activation? activation, long[]? registers)
    {
        if (activation is null) return;

        if (registers is not null) activation.Top = activation.Space.Load(activation.Bias + _frameTop);

        activation.Registers = registers;
    }

    /// <summary>
    ///     Lowers the frame limit of the run that owns the save band below the one compiled into the build.
    /// </summary>
    internal void CapFrames(Space space, long bias, byte zero, long top)
    {
        space.Store(bias + _saveBase + zero, _saveBase - top);
    }

    internal void Stash(Activation activation)
    {
        var parked = activation.SavedBand ??= new long[_saveCells];
        for (var cell = 0; cell < parked.Length; cell++)
            parked[cell] = activation.Space.Load(activation.Bias + _saveBase + cell);
    }

    internal void Unstash(Activation activation)
    {
        if (activation.SavedBand is not { } parked) return;

        for (var cell = 0; cell < parked.Length; cell++)
            activation.Space.Store(activation.Bias + _saveBase + cell, parked[cell]);
    }

    private Activation Begin(Space space, long bias, Port port, long ceiling, long from, long limit, ulong seed)
    {
#if VMGUARDS
        if (space is null) throw new ArgumentNullException(nameof(space));
#endif

        lock (_activations)
        {
            for (var at = 0; at < _count; at++) _runStack[at] = null;

            _count = 0;
        }

        var opened = Push(new Activation(space, bias, 0, _saveBase));
        _port = port;
        _heap = new CollectedHeap(from, limit);
        _seed = seed;
        _statics = ceiling;
        _break = from;
        _frameTop = _saveBase + port.FramePointer;

        return opened;
    }

    private Activation Push(Activation activation)
    {
        lock (_activations)
        {
            if (_count == _runStack.Length)
            {
                var grown = new Activation?[_count * 2];
                for (var at = 0; at < _count; at++) grown[at] = _runStack[at];

                _runStack = grown;
            }

            _runStack[_count] = activation;
            _count++;
        }

        return activation;
    }

    internal bool IsAllocationCall(int index)
    {
        return index == _hostCall;
    }

    internal long TakeRun(long[] registers, long[] frame, int argumentBase)
    {
        var heap = RequireHeap();
        var asked = _port!.ReadRegister(registers, argumentBase);
        _states.TryGetValue(frame, out var own);

        heap.Enter(own);
        try
        {
            var at = heap.Take(asked);
            if (at < 0)
            {
                Collect(heap, own);
                at = heap.Take(asked);
            }

            if (at < 0) return heap.Limit;

            ZeroNewCells(heap);

            return at;
        }
        finally
        {
            heap.Leave();
        }
    }

    internal long TakeRunAtLevel(long[] registers, int argumentBase)
    {
        var heap = RequireHeap();
        var asked = _port!.ReadRegister(registers, argumentBase);

        heap.Enter(null);
        try
        {
            var at = heap.Take(asked);
            if (at < 0)
            {
                Collect(heap, null);
                at = heap.Take(asked);
            }

            return at < 0 ? heap.Limit : at;
        }
        finally
        {
            heap.Leave();
        }
    }

    internal HeapState? ParkState(long[] frame)
    {
        if (!_states.TryGetValue(frame, out var current)) return null;

        current.Park();

        return current;
    }

    internal void UnparkState(HeapState? parked)
    {
        parked?.Unpark();
    }

    internal void AddState(MachineState state)
    {
#if VMGUARDS
        if (state is null) throw new ArgumentNullException(nameof(state));
#endif

        var heap = RequireHeap();

        // A reused state still records the frame top of its last run.
        state.Store(_frameTop, 0, _seed);
        _states[state.frames] = heap.RegisterState(state);
    }

    internal void RemoveState(MachineState state)
    {
#if VMGUARDS
        if (state is null) throw new ArgumentNullException(nameof(state));
#endif

        if (_states.TryRemove(state.frames, out var current)) RequireHeap().RemoveState(current);
    }

    /// <summary>Takes a run without references for an array the host places before anything runs.</summary>
    internal long TakePlain(int cells)
    {
        var heap = RequireHeap();
        heap.Enter(null);
        try
        {
            var at = heap.Take(cells);
            if (at < 0)
            {
                Collect(heap, null);
                at = heap.Take(cells);
            }

            if (at < 0) throw new OutOfMemoryException();

            ZeroNewCells(heap);

            return at;
        }
        finally
        {
            heap.Leave();
        }
    }

    internal void Keep(long address)
    {
        RequireHeap().Keep(address);
    }

    private void ZeroNewCells(CollectedHeap heap)
    {
        _runner?.ZeroCells(heap.UnwrittenFrom(), heap.UnwrittenTo());
    }

    private void Collect(CollectedHeap heap, HeapState? own)
    {
        heap.BeginCollection(own);

        for (var at = 0; at < heap.StateCount; at++)
            MarkStateRoots(heap, (MachineState)heap.StateAt(at).Block);

        Activation[] runs;
        lock (_activations)
        {
            runs = new Activation[_count];
            for (var at = 0; at < _count; at++) runs[at] = _runStack[at]!;
        }

        for (var run = _variantBase ? 1 : 0; run < runs.Length; run++)
            MarkRunRoots(heap, runs[run]);

        var newest = runs[runs.Length - 1];
        var space = newest.Space;
        var bias = newest.Bias;
        for (var cell = _statics; cell < _break - 1; cell++) heap.MarkRoot(space.Load(bias + cell));

        long position;
        while ((position = heap.Next()) >= 0) heap.MarkWord(space.Load(bias + position));

        heap.Sweep();
        while ((position = heap.NextCleared()) >= 0) space.Store(bias + position, 0);
    }

    private void MarkRunRoots(CollectedHeap heap, Activation run)
    {
        var space = run.Space;
        var bias = run.Bias;

        if (run.Registers is { } registers)
            for (var register = 0; register < registers.Length; register++)
                heap.MarkRoot(_port!.ReadRegister(registers, register));

        var top = run.Registers is null ? space.Load(bias + _frameTop) : run.Top;
        if (top < run.Base || top > run.Limit) top = run.Limit;

        for (var cell = run.Base; cell < top; cell++) heap.MarkRoot(space.Load(bias + cell));
        for (var cell = 0; cell < _saveCells; cell++) heap.MarkRoot(space.Load(bias + _saveBase + cell));

        if (run.SavedBand is { } parked)
            for (var cell = 0; cell < parked.Length; cell++)
                heap.MarkRoot(parked[cell]);
    }

    private void MarkStateRoots(CollectedHeap heap, MachineState state)
    {
        for (var register = 0; register < state.registers.Length; register++)
            heap.MarkRoot(_port!.ReadRegister(state.registers, register));

        var top = state.Load(_frameTop, _seed);
        if (top < 0 || top > _saveBase) top = _saveBase;

        for (long cell = 0; cell < top; cell++) heap.MarkRoot(state.Load(cell, _seed));
        for (var cell = 0; cell < _saveCells; cell++) heap.MarkRoot(state.Load(_saveBase + cell, _seed));
    }

    private CollectedHeap RequireHeap()
    {
        return _heap ?? throw new InvalidOperationException("No variant has opened this heap.");
    }
}
