using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Dispatch;
using CyutieVM.Core.Vm.Heap;

namespace CyutieVM.Core.Vm.TinyVm;

internal sealed class ShapeRunner
{
    private readonly long[] _a;
    private readonly RollingBlockEncryption? _decryptor;
    private readonly int[] _destinationOffsets;
    private readonly long[] _destinationLiterals;
    private readonly ShapeRun[] _shapes;

    private Space? _space;
    private readonly RegisterLayout _registers;

    /// <summary>Where the shapes driven by this variant expect each field of a word.</summary>
    private readonly LaneLayout _lanes;

    private readonly KeyedDispatch? _map;
    private readonly MemoryMap _memory;
    private readonly int _bodyCount;

    private readonly Port _port;
    private readonly int[] _regionStarts;
    private readonly ulong _seed;
    private readonly int[] _sourceOffsets;

    private readonly MachineState _state;
    private readonly long[] _sourceLiterals;
    private readonly long[] _tables;
    private readonly long[] _words;
    private readonly int _zeroRegister;

    private int _callDepth;

    private int _ownerThread;

    private readonly object _runLock = new();

    /// <summary>Returned runs that no state uses. Each is a pair of start and end cells.</summary>
    private readonly long[] _free = new long[RunsAtOnce * 2];

    private int _freeCount;

    private readonly long _runSize;

    private const int RunsAtOnce = 16;

    /// <summary>The number of cells at the start of the frames that a reused state sets to zero.</summary>
    private const int EnteredCells = 1024;

    /// <summary>States released by finished calls. The next call reuses one.</summary>
    private readonly MachineState?[] _spare = new MachineState?[RunsAtOnce];

    private int _spareCount;

    /// <summary>The first cell not yet given to any state.</summary>
    private long _watermark;

    /// <summary>The first cell past the heap. No run may cross it.</summary>
    private long _ceiling;

    /// <summary>The first cell of the text. The heap stops below it.</summary>
    private readonly long _limit;

    /// <summary><c>null</c> if each state bump allocates in its own run.</summary>
    private readonly HeapCollector? _heap;

    internal ShapeRunner(
        long[] words,
        int[] destinationOffsets,
        int[] sourceOffsets,
        long[] destinationLiterals,
        long[] sourceLiterals,
        IReadOnlyList<int> regions,
        ulong seed,
        int variant,
        RegisterLayout draw,
        MemoryMap memory,
        int cells,
        int heapBase,
        RollingBlockEncryption? decryptor,
        KeyedDispatch? map,
        Port port,
        ShapeRun[]? built,
        byte[][]? masked = null,
        HeapCollector? heap = null)
    {
        // Do not add a fallback here. A reachability walk would then keep the reference machine in every artifact.
        if (built is null || built.Length == 0)
            throw new ArgumentException("A variant runs the shapes a build built.", nameof(built));

        _shapes = built;
        _port = port;
        _map = map;
        _words = words;
        _lanes = LaneLayout.FromSeed(seed);
        _regionStarts = regions is { Count: > 0 } ? [.. regions] : [0];
        _seed = seed;
        _bodyCount = variant < 1 ? 1 : variant;
        _registers = draw;
        _decryptor = decryptor;
        _tables = Key.BuildTables(seed, Key.TableCount);

        _a = new long[words.Length];
        _destinationOffsets = new int[words.Length];
        _sourceOffsets = new int[words.Length];
        _destinationLiterals = new long[words.Length];
        _sourceLiterals = new long[words.Length];

        if (decryptor is null)
        {
            Array.Copy(destinationOffsets, _destinationOffsets, _destinationOffsets.Length);
            Array.Copy(sourceOffsets, _sourceOffsets, _sourceOffsets.Length);
            Array.Copy(destinationLiterals, _destinationLiterals, _destinationLiterals.Length);
            Array.Copy(sourceLiterals, _sourceLiterals, _sourceLiterals.Length);
        }

        _zeroRegister = draw.Zero;
        _memory = memory;

        // Every state over this band acts as another thread of the program with its own registers and frames and a
        // shared heap.
        Cells = cells;

        // The heap stops below the literals at the top of memory. The strings can be unmasked here because cells store
        // the characters masked.
        var literals = UnmaskConstants(masked, seed, out var runs);
        var extents = ExtentsOf(literals, runs);
        var limit = TextLayout.Limit(cells, extents);

        // A heap that places runs writes its cells as it hands them out and they are left unwritten here.
        _state = new MachineState(
            MachineState.CreateBand(cells, seed, memory.FrameCeiling, heap is { PlacesRuns: true } ? heapBase : cells, limit),
            seed, memory, draw);

        _state.Store(_memory.HeapCursorCell, heapBase, seed);

        // The starting program keeps the whole heap. A later state gets a run from the part that program has not
        // reached.
        _watermark = heapBase;

        // At least one cell. A band too small to divide then hands out runs that fail at their own limit.
        _runSize = Math.Max(1, (cells - heapBase) / RunsAtOnce);
        _ceiling = cells;
        _limit = limit;
        _state.Store(_memory.HeapLimitCell, limit, seed);

        _heap = heap;
        heap?.Open(this, port, memory.FrameCeiling, heapBase, limit, seed);

        _state.Store(TextLayout.SignLengthAddress(cells), TextLayout.SignLength(), seed);

        var sign = TextLayout.SignCharacters();
        var signAt = TextLayout.SignCharactersAddress(cells);
        for (var c = 0; c < sign.Length && c < TextLayout.SignCharacterCells; c++)
            _state.Store(signAt + c, sign[c], seed);

        for (var i = 0; i < literals.Length; i++)
        {
            var run = TextLayout.AddressOf(cells, extents, i);
            var laid = runs[i];
            if (laid is not null)
            {
                for (var c = 0; c < laid.Length; c++)
                    _state.Store(run + c, laid[c], seed);

                continue;
            }

            _state.Store(run + MemoryMap.ArrayLengthOffset, literals[i].Length, seed);
            for (var c = 0; c < literals[i].Length; c++)
                _state.Store(run + MemoryMap.ArrayElementBase + c, literals[i][c], seed);
        }
    }

    internal void ZeroCells(long from, long to)
    {
        _state.ZeroCells(from, to, _seed);
    }

    /// <summary>Gets the cell count of the variant's address space including frames.</summary>
    internal int Cells { get; }

    internal Space AddressSpace => _space ??= new Space(Load, Store);

    internal long Load(long at)
    {
        return _state.Load(at, _seed);
    }

    internal void Store(long at, long value)
    {
        _state.Store(at, value, _seed);
    }

    internal MachineState CreateState()
    {
        MachineState? spare = null;
        lock (_runLock)
        {
            if (_spareCount > 0)
            {
                _spareCount--;
                spare = _spare[_spareCount];
                _spare[_spareCount] = null;
            }
        }

        var st = spare is null ? new MachineState(_state.band, _seed, _memory, _registers) : ResetState(spare);

        if (_heap is not null)
        {
            st.Store(_memory.HeapLimitCell, _limit, _seed);

            return st;
        }

        // A fresh state's heap cursor and limit are zero and allocating against them would overwrite the frame band.
        lock (_runLock)
        {
            long from;
            long to;

            if (_freeCount > 0)
            {
                _freeCount--;
                from = _free[_freeCount * 2];
                to = _free[(_freeCount * 2) + 1];
            }
            else
            {
                // The run is cut from the current cursor of the starting program to avoid cells it already uses.
                var reached = _state.Load(_memory.HeapCursorCell, _seed);
                if (_watermark < reached) _watermark = reached;

                // The last run may be short or empty. A state with an empty run faults at its own limit.
                from = _watermark;
                to = Math.Min(from + _runSize, _ceiling);
                _watermark = to;
            }

            st.runEnd = to;

            st.Store(_memory.HeapCursorCell, from, _seed);
            st.Store(_memory.HeapLimitCell, to, _seed);
        }

        return st;
    }

    internal MachineState CreateImageState(long imageRoot, long heapLimit)
    {
        var st = CreateState();
        st.Store(_memory.ImageRootCell, imageRoot, _seed);

        if (st.Load(_memory.HeapLimitCell, _seed) > heapLimit) st.Store(_memory.HeapLimitCell, heapLimit, _seed);

        return st;
    }

    private MachineState ResetState(MachineState st)
    {
        Array.Clear(st.registers);
        st.rollingKey = 0;
        for (var at = 0; at < EnteredCells && at < st.frames.Length; at++) st.Store(at, 0, _seed);

        return st;
    }

    private void Reclaim(MachineState st)
    {
        if (ReferenceEquals(st, _state)) return;

        lock (_runLock)
        {
            if (st.runEnd != 0) ReturnRun(st);

            if (_spareCount < _spare.Length)
            {
                _spare[_spareCount] = st;
                _spareCount++;
            }
        }
    }

    private void ReturnRun(MachineState st)
    {
        var cursor = st.Load(_memory.HeapCursorCell, _seed);
        if (_watermark == st.runEnd) _watermark = cursor;
        else if (cursor < st.runEnd && _freeCount < RunsAtOnce)
        {
            _free[_freeCount * 2] = cursor;
            _free[(_freeCount * 2) + 1] = st.runEnd;
            _freeCount++;
        }

        st.runEnd = 0;
    }

    internal long Run(int entry)
    {
        return Run(_state, entry);
    }

    internal long Enter(int entry, long[] arguments)
    {
#if VMGUARDS
        if (arguments is null) throw new ArgumentNullException(nameof(arguments));
        if (arguments.Length > _gl.EntryArgumentCapacity)
            throw new ArgumentException(
                $"An entered method takes at most {_gl.EntryArgumentCapacity} arguments in "
                + $"registers, not {arguments.Length}.",
                nameof(arguments));
#endif

        for (var i = 0; i < arguments.Length; i++)
            _port.WriteRegister(_state.registers, _registers.EntryArgument(i), arguments[i]);

        return Run(_state, entry);
    }

    internal long WriteArray(long[] elements)
    {
#if VMGUARDS
        if (elements is null) throw new ArgumentNullException(nameof(elements));
#endif

        var cells = MemoryMap.ArrayElementBase + elements.Length;
        var at = _heap?.TakePlain(cells) ?? Load(_memory.HeapCursorCell);
        Store(at + MemoryMap.ArrayLengthOffset, elements.Length);
        for (var i = 0; i < elements.Length; i++)
            Store(at + MemoryMap.ArrayElementBase + i, elements[i]);

        if (_heap is null) Store(_memory.HeapCursorCell, at + cells);

        return at;
    }

    internal long Run(MachineState st, int entry)
    {
        // Threads can share a variant because each state has its own lanes and rolling key. A decryptor that rewrites
        // its blocks cannot be shared because a second thread would store the first thread's plaintext under a stale
        // key.
        if (_decryptor is { RewritesStoredBlocks: true })
        {
            var caller = Environment.CurrentManagedThreadId;
            var prior = Interlocked.CompareExchange(ref _ownerThread, caller, 0);
            if (prior != 0 && prior != caller)
                throw new NotSupportedException(
                    "A metamorphic block decryptor rewrites what it stores and cannot serve a second thread of "
                    + "execution.");

            Interlocked.Increment(ref _callDepth);
            try
            {
                return RunRegistered(st, entry);
            }
            finally
            {
                Reclaim(st);
                if (Interlocked.Decrement(ref _callDepth) == 0) _ownerThread = 0;
            }
        }

        try
        {
            return RunRegistered(st, entry);
        }
        finally
        {
            Reclaim(st);
        }
    }

    private long RunRegistered(MachineState st, int entry)
    {
        if (_heap is null) return RunCore(st, entry);

        _heap.AddState(st);
        try
        {
            return RunCore(st, entry);
        }
        finally
        {
            _heap.RemoveState(st);
        }
    }

    private long RunCore(MachineState st, int entry)
    {
        var p = entry;
        while (p >= 0 && p < _words.Length)
        {
            var i = RegionSearch.Find(_regionStarts, p);
            var lo = _regionStarts[i];
            var hi = i + 1 < _regionStarts.Length ? _regionStarts[i + 1] : _words.Length;
            var w = Key.SlotForVariant(i, _bodyCount);

            Materialise(st, i, lo, hi);

            p = _shapes[w % _shapes.Length](st.words!, st.destinationOffsets!, st.sourceOffsets!, st.destinationLiterals!, st.sourceLiterals!, st.registers, st.band,
                st.frames, _tables, _zeroRegister, p, lo, hi, i, _port);
        }

        var k = _registers.ReturnAddress;
        return k == _registers.Zero ? 0 : _port.ReadRegister(st.registers, k);
    }

    private void Materialise(MachineState st, int region, int lo, int hi)
    {
        st.AllocateLanes(_words.Length);
        var a = st.words!;

        // A loaded region is skipped if it is entered under the same key or has its own key. A region that rewrites its
        // bytes on entry is never skipped because its stored ciphertext would fall a step behind.
        var keeps = _decryptor is { } cache && region < cache.Renews.Length && !cache.Renews[region];
        var entered = st.rollingKey;
        if (keeps)
        {
            var count = _decryptor!.Renews.Length;
            st.regionLoaded ??= new bool[count];
            st.entryKeys ??= new ulong[count];
            st.exitKeys ??= new ulong[count];

            // Lanes written before a secret bound a region's key are discarded.
            if (st.bindCount != _decryptor.BindCount)
            {
                Array.Clear(st.regionLoaded);
                st.bindCount = _decryptor.BindCount;
            }

            if (st.regionLoaded[region] && (_decryptor.OwnKey[region] || st.entryKeys[region] == entered))
            {
                st.rollingKey = st.exitKeys[region];

                return;
            }
        }

        if (_decryptor is null)
        {
            st.CopyLanes(_destinationOffsets, _sourceOffsets, _destinationLiterals, _sourceLiterals);

            for (var at = lo; at < hi && at < a.Length; at++)
                a[at] = _words[at];

            return;
        }

        // The rolling key belongs to the state. A key shared by the variant would be advanced by other threads on other
        // routes.
        var roll = st.rollingKey;
        var block = _decryptor.EnterBlock(region, ref roll, ref st.plain);
        st.rollingKey = roll;

        BlobLoader.ReadRegion(block.Span, _lanes, _map, region, a, st.destinationOffsets!, st.sourceOffsets!, st.destinationLiterals!, st.sourceLiterals!, lo);

        // Releasing the block leaves no readable region behind.
        _decryptor.ReleaseBlock(block);

        if (keeps)
        {
            st.regionLoaded![region] = true;
            st.entryKeys![region] = entered;
            st.exitKeys![region] = st.rollingKey;
        }
    }
    internal static string[] UnmaskConstants(byte[][]? masked, ulong seed, out long[][] runs)
    {
        var count = masked is null ? 0 : masked.Length;
        var texts = new string[count];
        runs = new long[count][];
        for (var i = 0; i < count; i++)
        {
            var plain = RollingBlockEncryption.MaskConstant(masked![i], seed, i);
            if (plain.Length == 0 || plain[0] != TextLayout.RunMark)
            {
                texts[i] = System.Text.Encoding.UTF8.GetString(plain);

                continue;
            }

            texts[i] = string.Empty;
            var cells = new long[(plain.Length - 1) / 8];
            for (var c = 0; c < cells.Length; c++)
            {
                long cell = 0;
                for (var b = 0; b < 8; b++)
                    cell |= (long)plain[1 + c * 8 + b] << (b * 8);

                cells[c] = cell;
            }

            runs[i] = cells;
        }

        return texts;
    }

    internal static int[] ExtentsOf(string[] texts, long[][] runs)
    {
        var extents = new int[texts.Length];
        for (var i = 0; i < extents.Length; i++)
            extents[i] = runs[i] is null ? TextLayout.ExtentOf(texts[i]) : runs[i].Length;

        return extents;
    }
}
