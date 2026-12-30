using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Heap;
using CyutieVM.Core.Vm.Dispatch;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Stacks interpreters around one program and runs it inside them.</summary>
public sealed class DepthStack
{
    /// <summary>The number of cells at the start of a frame region that each entry sets to zero.</summary>
    private const int EnteredCells = 1024;

    /// <summary>
    ///     The cells between the frame regions lent to entries and the save band at the top of the frame band.
    /// </summary>
    private const int FrameGap = 1024;

    /// <summary>
    ///     The smallest frame band that still leaves a program its own frames beside the regions lent to entries.
    /// </summary>
    private const int LendingCeiling = 1 << 19;

    private readonly int _depth;
    private readonly RegisterLayout _registers;
    private readonly MemoryMap _memory;

    private readonly Port _registerPort;

    private readonly HeaderLayout _header;

    private readonly DepthInterpreter _interpreter;

    private readonly Materialiser _program;
    private readonly int _programHeapBase;

    private readonly ulong _programSeed;

    private long[]? _interpreterWords;

    private int[] _interpreterDestinationOffsets = [];
    private int[] _interpreterSourceOffsets = [];
    private long[] _interpreterDestinationLiterals = [];
    private long[] _interpreterSourceLiterals = [];
    private IReadOnlyList<int> _interpreterRegions = [];
    private int _interpreterEntry;
    private byte[][]? _interpreterBlocks;
    private bool[]? _interpreterChained;
    private bool[]? _interpreterRenewable;
    private KeyedDispatch? _interpreterMap;
    private RegisterLayout? _interpreterRegisters;

    private readonly ShapeRun[]? _shapes;

    private readonly int _variant;

    /// <summary>The program's unmasked strings.</summary>
    private string[]? _text;

    /// <summary>The cells of each pool entry that is a run. A string entry has none.</summary>
    private long[][]? _runs;

    /// <summary>The garbage collected heap of the program. <c>null</c> if the build enabled none.</summary>
    private HeapCollector? _heap;

    /// <summary>Initializes a stack of interpreters around one program.</summary>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="interpreter">The interpreter to stack around it.</param>
    /// <param name="depth">How many interpreters to stack. 1 runs the program inside a single interpreter.</param>
    /// <param name="variant">How many shapes each level's interpreter is spread across. At least one.</param>
    /// <param name="shapes">The shapes this build built for the interpreter's own set.</param>
    /// <param name="held">
    ///     The unwrapping of the same program that the run above this stack has. <c>null</c> builds one.
    /// </param>
    /// <param name="stacked">
    ///     The interpreters of the levels with the innermost first. <c>null</c> uses the one shared by all levels.
    /// </param>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when <paramref name="depth" /> is below one.</exception>
    public DepthStack(
        byte[] blob, int heapBase, byte[] keyMaterial, DepthInterpreter interpreter, int depth,
        int variant = 0, ShapeRun[]? shapes = null, RollingBlockEncryption? held = null,
        DepthInterpreter[]? stacked = null)
    {
#if VMGUARDS
        if (blob is null) throw new ArgumentNullException(nameof(blob));
        if (keyMaterial is null) throw new ArgumentNullException(nameof(keyMaterial));
        if (interpreter is null) throw new ArgumentNullException(nameof(interpreter));
        if (depth < 1)
            throw new ArgumentOutOfRangeException(
                nameof(depth), depth, "Depth zero is a program with no interpreter around it. The "
                                      + "ordinary host runs that.");
#endif

        _variant = variant < 1 ? 1 : variant;
        _shapes = shapes;

        var seed = RecoverSeed(keyMaterial);

        _header = HeaderLayout.FromSeed(RecoverSeed(interpreter.KeyMaterial));
        _program = new Materialiser(blob, seed, _header, held);
        _registers = RegisterLayout.FromSeed(seed);
        _memory = MemoryMap.FromSeed(seed);
        _registerPort = new Port(_registers, BoundaryLayout.FromSeed(seed));
        _programSeed = seed;
        _programHeapBase = heapBase;
        _interpreter = interpreter;
        _depth = depth;

        _levelInterpreters = stacked;
    }

    /// <summary>The interpreter of each level or <c>null</c> if the build did not give one per level.</summary>
    private readonly DepthInterpreter[]? _levelInterpreters;

    private void GetInterpreter(int level, out DepthInterpreter interpreter)
    {
        if (_levelInterpreters is not { Length: > 0 } stack)
        {
            interpreter = _interpreter;

            return;
        }

        interpreter = stack[level - 1 < stack.Length ? level - 1 : stack.Length - 1];
    }

    /// <summary>Gets where the program begins.</summary>
    public int Entry => _program.Entry;

    /// <summary>Gets the program's constant pool in its masked form. Its handles point into it.</summary>
    public byte[][] Constants => _program.Constants;

    /// <summary>Gets the seed the pool's entries are masked under.</summary>
    public ulong ConstantSeed => _programSeed;

    /// <summary>Gets how many cells the program's own address space has.</summary>
    public int Cells => CellsWith(_heap);

    private int CellsWith(HeapCollector? heap)
    {
        return _memory.DefaultCells + (_programHeapBase - _memory.HeapBase) + (heap?.Cells ?? 0);
    }

    internal void UseHeap(HeapCollector heap)
    {
        _heap = heap;
    }

    /// <summary>Builds a boundary with everything a program can reach without being passed it.</summary>
    /// <param name="draw">The masking applied to the program's registers.</param>
    /// <param name="types">The framework types a program tests against by index.</param>
    /// <param name="boundary">The numbering of the host calls on it.</param>
    /// <returns>The boundary with only the services.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any argument is <c>null</c>.</exception>
    public static Port CreateServices(RegisterLayout draw, Type[] types, BoundaryLayout boundary)
    {
        var port = new Port(draw, boundary);
        ServiceSet.Bind(port, types);

        return port;
    }

    /// <summary>Runs the program one level down from an entry address.</summary>
    /// <param name="below">The services the program one level down reaches.</param>
    /// <param name="entry">Where in the program to begin.</param>
    /// <param name="arguments">The values to place in the entry argument registers.</param>
    /// <returns>What the program left in its return address register.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either reference argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    ///     Occurs when more arguments are given than the entry contract places in registers.
    /// </exception>
    /// <exception cref="NotSupportedException">
    ///     Occurs when a level ends its run before the end of the program it reads.
    /// </exception>
    public long Run(Port below, int entry, long[] arguments)
    {
        return RunEntry(below, entry, null, 0, 0, arguments);
    }

    internal long RunEntry(
        Port below, int entry, Space? caller, long bias,
        int callerCells, long[] arguments)
    {
#if VMGUARDS
        if (below is null) throw new ArgumentNullException(nameof(below));
        if (arguments is null) throw new ArgumentNullException(nameof(arguments));
        if (arguments.Length > _draw.EntryArgumentCapacity)
            throw new ArgumentException(
                $"An entered method takes at most {_draw.EntryArgumentCapacity} arguments in "
                + $"registers, not {arguments.Length}.",
                nameof(arguments));
#endif

        // An entry from inside the whole program at a level gets its own frame region and uses that program's cells
        // without a copy.
        if (caller is not null && LevelRun.Current() is { } outer && ReferenceEquals(outer.Space, caller)
            && outer.Regions is not null)
            return RunSharing(outer, entry, arguments);

        return RunCopying(below, entry, caller, bias, callerCells, arguments);
    }

    private long RunSharing(LevelRun outer, int entry, long[] arguments)
    {
        var regions = outer.Regions!;
        var variantr = outer.ShapeRunner!;
        var space = outer.Space;
        var program = _program.Fork();
        var run = new LevelRun(
            space, outer.Bias, outer.Cells, outer.Services, outer.Heap, outer.Decryptor, program)
        {
            ShapeRunner = variantr,
            EntryAddress = outer.EntryAddress,
            HeapLimit = outer.HeapLimit,
            Regions = regions
        };

        var slot = regions.Lend();
        var head = regions.HeadOf(slot);
        var frames = regions.FramesOf(slot);
        var heap = outer.Heap;
        var before = LevelRun.ThreadRun;
        var acquired = false;

        try
        {
            var image = Image.BuildHead(
                program.Count, entry, _registers, _header, outer.Cells, head, program.Tables, outer.Bias);
            Place(image, head, null, 0, 0, arguments, outer.Cells, 0, frames);

            for (var i = 0; i < image.Length; i++) space.Store(head + i, image[i]);
            for (var i = 0; i < EnteredCells; i++) space.Store(outer.Bias + frames + i, 0);

            if (heap is not null) run.Activation = heap.JoinRun(space, outer.Bias, frames, frames + EntryRegions.FrameCells);

            LevelRun.ThreadRun = run;
            regions.Acquire(run);
            acquired = true;

            heap?.CapFrames(space, outer.Bias, _registers.Zero, frames + EntryRegions.FrameCells);

            var answer = variantr.Run(variantr.CreateImageState(head, outer.HeapLimit), run.EntryAddress);
            ThrowIfStopped(space, (int)head, 0);

            return answer;
        }
        finally
        {
            if (acquired)
            {
                regions.Forget(run);
                regions.Release();
            }

            if (heap is not null && run.Activation is not null) heap.EndRun(run.Activation);

            LevelRun.ThreadRun = before;
            regions.ReturnSlot(slot);
        }
    }

    private long RunCopying(
        Port below, int entry, Space? caller, long bias,
        int callerCells, long[] arguments)
    {
        if (caller is null) return RunInOwnVariant(below, entry, null, bias, callerCells, arguments);

        var turns = LevelRun.CopyGate();
        Monitor.Enter(turns);

        try
        {
            return RunInOwnVariant(below, entry, caller, bias, callerCells, arguments);
        }
        finally
        {
            Monitor.Exit(turns);
        }
    }

    private long RunInOwnVariant(
        Port below, int entry, Space? caller, long bias,
        int callerCells, long[] arguments)
    {
        // The secret host call is registered for each program because it binds keys into that program's unwrapping.
        var program = _program.Fork();
        if (program.Decryptor is { } unwrapping && program.SecretRegions.Length > 0)
            SecretService.RegisterInto(
                below, unwrapping, _programSeed, program.SecretRegions, program.SecretRounds);

        // The host calls are registered before the interpreter exists and read these cells later. The first is the
        // interpreter's address space and the third is where the innermost program's band starts.
        var cells = new object?[3];

        var root = ImageRoot(_interpreter.HeapBase, _memory);

        // A whole program allocates on this stack's heap and a method entered part way through a run uses the caller's.
        var heap = _heap ?? below.Heap;
        var services = below;
        var innerCells = CellsWith(heap);

        if (_text is null) _text = ShapeRunner.UnmaskConstants(program.Constants, _programSeed, out _runs);
        var text = _text;
        var runs = _runs!;
        var extents = ShapeRunner.ExtentsOf(text, runs);
        var heapLimit = heap is null ? innerCells : TextLayout.Limit(innerCells, extents);
        var image = Image.Build(
            program.Count, entry, _registers, _memory, _header, innerCells, _programHeapBase, heapLimit,
            root, program.Tables);

        Place(image, root, caller, bias, callerCells, arguments, innerCells, heapLimit, 0);
        WriteText(image, root, innerCells, text, runs, extents);

        var started = image;

        // A whole program at one level lends the entries made from inside it a head and a frame region each.
        var owns = _heap is not null && caller is null;
        var lends = owns && _depth == 1 && _memory.FrameCeiling >= LendingCeiling;
        var headCells = lends ? Image.HeadLength(program.Count, _registers) : 0;

        // The programs that the levels read with the innermost first. Each has its own unwrapping because entering a
        // block advances its rolling key.
        List<Materialiser> programs = [program];
        var stride = 0L;
        for (var level = 1; level < _depth; level++)
        {
            GetInterpreter(level, out var running);
            var deeper = new Materialiser(running.Blob, RecoverSeed(running.KeyMaterial), _header);
            image = Wrap(
                deeper,
                RegisterLayout.FromSeed(RecoverSeed(running.KeyMaterial)),
                _header,
                running.HeapBase,
                image,
                root,
                _memory,
                out stride);
            programs.Add(deeper);
        }

        for (var level = 1; level < _depth; level++)
        {
            // An inner interpreter's host calls arrive with addresses in the space of the interpreter around it. Its
            // table gets the start of that space.
            var origin = (_depth - level) * stride;
            var deeper = below;
            var reading = programs[level - 1];

            // The table of each level must use the host call indices of its own interpreter.
            GetInterpreter(level, out var serving);
            var table = new Port(
                RegisterLayout.FromSeed(RecoverSeed(serving.KeyMaterial)),
                BoundaryLayout.FromSeed(RecoverSeed(serving.KeyMaterial)));
            var binding = new LevelBinding(deeper, reading, origin, cells);
            table.Register(serving.HostCall, new Call(binding.Cross));
            table.Register(serving.FetchCall, new Call(binding.Fetch));
            below = table;
        }

        var lent = headCells * EntryRegions.Count;
        var variantr = BuildRunner(image.Length + lent, below, programs[_depth - 1], cells, out var begins);
        cells[0] = variantr.AddressSpace;

        for (var i = 0; i < image.Length; i++)
            variantr.AddressSpace.Store(root + i, image[i]);

        variantr.AddressSpace.Store(_memory.ImageRootCell, root);

        // A method entered part way through this run uses the program's band. The rest of the variant's memory belongs
        // to the interpreter.
        var innermost = (_depth - 1) * stride;
        var band = innermost + variantr.AddressSpace.Load(innermost + root + _header.CellOf(Image.MemoryBase));

        cells[2] = band;

        var run = new LevelRun(variantr.AddressSpace, band, innerCells, services, heap, program.Decryptor, program)
        {
            ShapeRunner = variantr,
            EntryAddress = begins,
            HeapLimit = root,
            OwnsCells = owns
        };

        if (lends)
            run.Regions = new EntryRegions(
                root + image.Length, headCells, _memory.FrameCeiling - FrameGap - (EntryRegions.Count * EntryRegions.FrameCells));

        // The heap opens over the band that now holds the image. A method entered part way through a run only lends its
        // cells to the heap that is already open.
        if (heap is not null)
        {
            run.Activation = owns
                ? heap.OpenAtLevel(variantr.AddressSpace, band, services, _memory.FrameCeiling, _programHeapBase, heapLimit, 0)
                : heap.Lend(variantr.AddressSpace, band);

            services.Heap = heap;
        }

        var interrupted = LevelRun.ThreadRun;
        var interruptedWhole = LevelRun.WholeProgram;
        var acquired = false;
        var taking = false;

        LevelRun.ThreadRun = run;
        if (owns) LevelRun.WholeProgram = run;

        long answer;
        try
        {
            if (run.Regions is { } regions)
            {
                regions.Acquire(run);
                acquired = true;

                heap?.CapFrames(variantr.AddressSpace, band, _registers.Zero, regions.FramesOf(0));
            }
            else if (owns)
            {
                Monitor.Enter(LevelRun.CopyGate());
                taking = true;
            }

            answer = variantr.Run(begins);
        }
        finally
        {
            if (taking) Monitor.Exit(LevelRun.CopyGate());

            if (acquired)
            {
                run.Regions!.Forget(run);
                run.Regions.Release();
            }

            if (heap is not null)
            {
                if (owns) services.Heap = null;
                else heap.EndRun(run.Activation!);
            }

            LevelRun.ThreadRun = interrupted;
            if (owns) LevelRun.WholeProgram = interruptedWhole;
        }

        ThrowIfStopped(variantr.AddressSpace, root, stride);
        CopyBack(variantr.AddressSpace, root, stride, innerCells, caller, bias, callerCells, started);

        return answer;
    }

    private void Place(
        long[] image, long at, Space? caller, long bias, int callerCells, long[] arguments,
        int cells, long heapLimit, long frames)
    {
        var registers = (int)(image[_header.CellOf(Image.RegistersBase)] - at);

        var file = _registerPort.CreateRegisters();
        for (var i = 0; i < arguments.Length; i++) _registerPort.WriteRegister(file, _registers.EntryArgument(i), arguments[i]);

        if (frames != 0) _registerPort.WriteRegister(file, _registers.FramePointer, frames);

        Array.Copy(file, 0, image, registers, file.Length);

        if (caller is null) return;

        // Copies the caller's cells at the same offsets. Frames are included to keep the caller's pointers valid one
        // level down.
        var memory = (int)(image[_header.CellOf(Image.MemoryBase)] - at);
        var carried = SharedCells(callerCells, cells);
        for (var i = 0; i < carried; i++) image[memory + i] = caller.Load(bias + i);

        // The copied cells include the heap cursor and the limit is set for this image. Allocation at depth continues
        // where the caller stopped and ends at the limit of this band.
        image[memory + _memory.HeapLimitCell] = heapLimit;
    }

    private void WriteText(long[] image, long at, int cells, string[] literals, long[][] runs, int[] extents)
    {
        var memory = (int)(image[_header.CellOf(Image.MemoryBase)] - at);
        image[memory + (int)TextLayout.SignLengthAddress(cells)] = TextLayout.SignLength();

        var sign = TextLayout.SignCharacters();
        var signAt = (int)TextLayout.SignCharactersAddress(cells);
        for (var c = 0; c < sign.Length && c < TextLayout.SignCharacterCells; c++)
            image[memory + signAt + c] = sign[c];

        for (var i = 0; i < literals.Length; i++)
        {
            var run = (int)TextLayout.AddressOf(cells, extents, i);
            var laid = runs[i];
            if (laid is not null)
            {
                for (var c = 0; c < laid.Length; c++)
                    image[memory + run + c] = laid[c];

                continue;
            }

            image[memory + run + MemoryMap.ArrayLengthOffset] = literals[i].Length;
            for (var c = 0; c < literals[i].Length; c++)
                image[memory + run + MemoryMap.ArrayElementBase + c] = literals[i][c];
        }
    }

    private void CopyBack(
        Space inner, int root, long stride, int cells, Space? caller, long bias,
        int callerCells, long[] started)
    {
        if (caller is null) return;

        var origin = (_depth - 1) * stride;
        var band = origin + inner.Load(origin + root + _header.CellOf(Image.MemoryBase));
        var memory = (int)(started[_header.CellOf(Image.MemoryBase)] - root);
        var carried = SharedCells(callerCells, cells);
        for (var i = _memory.FrameCeiling; i < carried; i++)
        {
            var now = inner.Load(band + i);
            if (now != started[memory + i]) caller.Store(bias + i, now);
        }
    }

    private static int SharedCells(int callerCells, int cells)
    {
        return callerCells < cells ? callerCells : cells;
    }

    private void ThrowIfStopped(Space inner, int root, long stride)
    {
        var status = Image.Exited;
        var stopped = 0L;
        var stoppedAt = 0;
        for (var k = 0; k < _depth; k++)
        {
            var at = root + k * stride;
            var reported = inner.Load(at + _header.CellOf(Image.Status));
            if (reported == Image.Exited) continue;

            status = reported;
            stopped = inner.Load(at + _header.CellOf(Image.StopPosition));
            stoppedAt = k + 1;
            break;
        }

        if (status == Image.BadInstruction)
            throw new NotSupportedException(
                $"The program at level {stoppedAt} stopped at {stopped} on a word carrying no instruction. Either a "
                + "region was never written into its image or the image and the interpreter reading it disagree.");

        if (status == Image.OutOfRange)
            throw new NotSupportedException(
                $"The program at level {stoppedAt} addressed a cell outside its own memory at {stopped}.");

        if (status == Image.NoRegion)
            throw new NotSupportedException(
                $"The program at level {stoppedAt} reached {stopped} that none of its regions covers. There is nothing "
                + "there to unwrap or run.");
    }

    private static long[] Wrap(
        Materialiser program,
        RegisterLayout draw,
        HeaderLayout header,
        int heapBase,
        long[] image,
        int root,
        MemoryMap memory,
        out long stride)
    {
        var cells = root + image.Length;
        var wrapped = Image.Build(
            program.Count,
            program.Entry,
            draw,
            memory,
            header,
            cells,
            heapBase,
            root,
            root,
            program.Tables);

        stride = wrapped[header.CellOf(Image.MemoryBase)];

        var band = (int)(stride - root);
        wrapped[band + memory.ImageRootCell] = root;
        Array.Copy(image, 0, wrapped, band + root, image.Length);

        return wrapped;
    }

    private static int ImageRoot(int heapBase, MemoryMap memory)
    {
        return memory.DefaultCells + (heapBase - memory.HeapBase);
    }

    private static ulong RecoverSeed(byte[] keyMaterial)
    {
        return keyMaterial.Length == 0 ? 0UL : SeedRecovery.DiversificationSeed(keyMaterial);
    }

    /// <summary>Serves the interpreter's host call out of the table one level down.</summary>
    internal static long Cross(
        Port below, long origin, long band, Space space,
        long[] arguments)
    {
        var index = (int)arguments[0];
        var file = origin + arguments[1];
        var at = (int)arguments[2];

        var inner = below.CreateRegisters();
        for (var n = 0; n < inner.Length; n++) inner[n] = space.Load(file + n);

        // The innermost program catches by mask and an exception from a host method is put in its pending cells with
        // its mask. The call that makes an exception is excluded because an entered method uses it to throw to the
        // host.
        long result;
        var held = below.Heap;
        var activation = LevelRun.ThreadRun?.Activation;
        try
        {
            held?.SetRegisters(activation, inner);
            result = held is not null && held.IsAllocationCall(index)
                ? held.TakeRunAtLevel(inner, at)
                : below.PassesRun(index)
                    ? CrossWithRun(below, index, inner, at, band, space)
                    : CallHost(below, index, inner, at);
        }
        catch (Exception raised) when (index != below.Numbering.MakeException
                                       && below.RaiseMaskFor(raised) is { } mask)
        {
            var frame = band + below.ReadRegister(inner, below.FramePointer);
            space.Store(frame + MemoryMap.PendingExceptionOffset, mask);
            space.Store(frame + MemoryMap.PendingExceptionObjectOffset, below.Intern(raised));
            result = 0;
        }
        finally
        {
            held?.SetRegisters(activation, null);
        }

        for (var n = 0; n < inner.Length; n++) space.Store(file + n, inner[n]);

        return result;
    }

    /// <summary>Releases the gate during the host call.</summary>
    private static long CallHost(Port below, int index, long[] inner, int at)
    {
        var run = LevelRun.ThreadRun;
        var parked = run is not null && run.ReleaseGate();
        try
        {
            return below.Invoke(index, inner, at);
        }
        finally
        {
            if (run is not null) run.AcquireGate(parked);
        }
    }

    private static long CrossWithRun(
        Port below, int index, long[] inner, int argumentBase, long band,
        Space space)
    {
        var at = band + below.ReadRegister(inner, argumentBase + below.Numbering.RunAddress);
        var count = (int)below.ReadRegister(inner, argumentBase + below.Numbering.RunLength);
        if (count < 0) count = 0;

        var cells = new long[count];
        if (!below.WritesRun(index))
            for (var i = 0; i < count; i++) cells[i] = space.Load(at + i);

        var run = LevelRun.ThreadRun;
        var parked = run is not null && run.ReleaseGate();
        long answer;
        try
        {
            answer = below.InvokeRun(index, inner, argumentBase, cells);
        }
        finally
        {
            if (run is not null) run.AcquireGate(parked);
        }

        if (below.WritesRun(index))
            for (var i = 0; i < count; i++) space.Store(at + i, cells[i]);

        return answer;
    }

    internal static long Fetch(
        Materialiser program, long origin, Space space,
        long[] arguments)
    {
        var image = origin + arguments[0];
        var position = (int)arguments[1];

        return program.WriteRegion(space, image, origin, position);
    }

    private ShapeRunner BuildRunner(
        int imageCells, Port below, Materialiser reading, object?[] space, out int entry)
    {
        var seed = RecoverSeed(_interpreter.KeyMaterial);
        LoadInterpreter(seed);
        var draw = _interpreterRegisters!;

        var port = CreateServices(draw, [], BoundaryLayout.FromSeed(seed));
        var binding = new LevelBinding(below, reading, 0, space);
        port.Register(_interpreter.HostCall, new Call(binding.Cross));
        port.Register(_interpreter.FetchCall, new Call(binding.Fetch));

        var room = _memory.DefaultCells + (_interpreter.HeapBase - _memory.HeapBase);

        entry = _interpreterEntry;

        var variantr = new ShapeRunner(
            _interpreterWords!,
            _interpreterDestinationOffsets,
            _interpreterSourceOffsets,
            _interpreterDestinationLiterals,
            _interpreterSourceLiterals,
            _interpreterRegions,
            seed,
            _variant,
            draw,
            _memory,
            room + imageCells,
            _interpreter.HeapBase,
            _interpreterBlocks is null
                ? null
                : RollingBlockEncryption.OverRegions(
                    _interpreterBlocks, seed, _interpreterChained!, _interpreterRenewable),
            _interpreterMap,
            port,
            _shapes);

        // Lowering the heap limit to the start of the image stops the interpreter from allocating into the program it
        // reads.
        variantr.Store(_memory.HeapLimitCell, room);

        return variantr;
    }

    private void LoadInterpreter(ulong seed)
    {
        if (_interpreterWords is not null) return;

        _interpreterMap = seed == 0 ? null : KeyedDispatch.FromSeed(seed, KeyedDispatch.DefaultTableCount);
        _interpreterRegisters = RegisterLayout.FromSeed(seed);

        var loaded = BlobLoader.LoadFlat(_interpreter.Blob, seed, _interpreterMap);

        _interpreterDestinationOffsets = loaded.DestinationOffsets;
        _interpreterSourceOffsets = loaded.SourceOffsets;
        _interpreterDestinationLiterals = loaded.DestinationLiterals;
        _interpreterSourceLiterals = loaded.SourceLiterals;
        _interpreterRegions = loaded.Regions;
        _interpreterEntry = loaded.Entry;
        _interpreterBlocks = loaded.EncryptedBlocks;
        _interpreterChained = loaded.Chained;
        _interpreterRenewable = loaded.Renewable;

        _interpreterWords = loaded.Words;
    }
}
