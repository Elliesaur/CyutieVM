using System.Text;
using CyutieVM.Core.Vm.Heap;
namespace CyutieVM.Core.Vm;

/// <summary>Represents the host side of a program's host boundary.</summary>
public sealed class Port
{
    private readonly object _gate;

    private readonly Dictionary<long, TypeInitializerGate> _gates;

    private readonly RegisterLayout _registers;

    private readonly BoundaryLayout _boundary;

    private readonly RunCall?[] _runs;

    private readonly Call?[] _services;

    private readonly List<object?> _slots;

    /// <summary>Finds an object's existing handle to give the object the same handle every time.</summary>
    private readonly Dictionary<object, long> _handles;

    /// <summary>The constant pool still masked as stored in the blob. <c>null</c> means there is none.</summary>
    private byte[][]? _masked;

    private ulong _maskedSeed;

    private Call?[] _externals = [];

    private Type[] _types = [];

    /// <summary>The raise bit of each exception type keyed by the hash of its name.</summary>
    private IReadOnlyDictionary<long, long>? _faults;

    private byte _framePointer;

    /// <summary>Initializes a port with a build's register masking and host call numbering.</summary>
    /// <param name="draw">The register layout that masks every register on this boundary.</param>
    /// <param name="boundary">The numbering of every host call on it.</param>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="draw" /> or <paramref name="boundary" /> is <c>null</c>.
    /// </exception>
    public Port(RegisterLayout draw, BoundaryLayout boundary)
    {
#if VMGUARDS
        if (draw is null) throw new ArgumentNullException(nameof(draw));
        if (boundary is null) throw new ArgumentNullException(nameof(boundary));
#endif

        _registers = draw;
        _boundary = boundary;
        _framePointer = draw.FramePointer;

        _runs = new RunCall?[boundary.FirstExternal];
        _services = new Call?[boundary.FirstExternal];

        _slots = [null];
        _handles = new Dictionary<object, long>(ReferenceEqualityComparer.Instance);
        _gate = new object();
        _gates = [];
    }

    /// <summary>Initializes a second boundary over one program's objects and gates.</summary>
    /// <param name="source">The boundary whose objects, gates and masking this one shares.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="source" /> is <c>null</c>.</exception>
    public Port(Port source)
    {
#if VMGUARDS
        if (source is null) throw new ArgumentNullException(nameof(source));
#endif

        _registers = source._registers;
        _boundary = source._boundary;
        _framePointer = source._framePointer;

        // This constructor does not chain. Each boundary has service tables of its own.
        _runs = new RunCall?[_boundary.FirstExternal];
        _services = new Call?[_boundary.FirstExternal];

        _faults = source._faults;
        _slots = source._slots;
        _handles = source._handles;
        _gate = source._gate;
        _gates = source._gates;
        _types = source._types;
        _masked = source._masked;
        _maskedSeed = source._maskedSeed;
    }

    /// <summary>Gets the numbering that identifies every host call on this boundary.</summary>
    public BoundaryLayout Numbering => _boundary;

    /// <summary>Gets the framework types this program tests and boxes against by index.</summary>
    public IReadOnlyList<Type> Types => _types;

    /// <summary>Gets the register this build's frame pointer lives in.</summary>
    public byte FramePointer => _framePointer;

    /// <summary>
    ///     Gets or sets the collected heap the program allocates on. <c>null</c> means it bumps a cursor.
    /// </summary>
    internal HeapCollector? Heap { get; set; }

    /// <summary>Sets which raise bit each exception type's name was assigned.</summary>
    /// <param name="bits">The bit of each type keyed by the hash of its name.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="bits" /> is <c>null</c>.</exception>
    public void BindFaults(IReadOnlyDictionary<long, long> bits)
    {
        _faults = bits;
    }

    /// <summary>Returns the raise mask for the type of a host exception.</summary>
    /// <param name="raised">The exception a host method threw.</param>
    /// <returns>The mask. <c>null</c> means that the exception propagates as usual.</returns>
    public long? RaiseMaskFor(Exception raised)
    {
#if VMGUARDS
        if (raised is null) throw new ArgumentNullException(nameof(raised));
#endif
        if (_faults is not { } bits) return null;

        var mask = 0L;
        for (var type = raised.GetType(); type is not null; type = type.BaseType)
            if (type.FullName is { } name && bits.TryGetValue(ExceptionNaming.Hash(name), out var bit))
                mask |= bit;

        return mask == 0 ? null : mask;
    }

    /// <summary>Reports whether a reference is an interned object handle.</summary>
    /// <param name="reference">The reference to classify.</param>
    /// <returns><c>true</c> when it is a handle into this port.</returns>
    public bool IsHandle(long reference)
    {
        return _boundary.IsHandle(reference);
    }

    /// <summary>Marshals one argument into the CLR object a declared parameter expects.</summary>
    /// <param name="port">The port resolving a reference handle.</param>
    /// <param name="held">The unmasked argument as the boundary decoded it.</param>
    /// <param name="target">The declared CLR parameter type.</param>
    /// <returns>The CLR object the target type expects.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="port" /> or <paramref name="target" /> is <c>null</c>.
    /// </exception>
    public static object? In(Port port, long held, Type target)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
        if (target is null) throw new ArgumentNullException(nameof(target));
#endif

        var t = Nullable.GetUnderlyingType(target) ?? target;

        if (t.IsEnum) return Enum.ToObject(t, held);

        if (t == typeof(float)) return (float)BitConverter.Int64BitsToDouble(held);
        if (t == typeof(double)) return BitConverter.Int64BitsToDouble(held);

        if (t == typeof(bool)) return held != 0;
        if (t == typeof(char)) return (char)held;
        if (t == typeof(byte)) return unchecked((byte)held);
        if (t == typeof(sbyte)) return unchecked((sbyte)held);
        if (t == typeof(short)) return unchecked((short)held);
        if (t == typeof(ushort)) return unchecked((ushort)held);
        if (t == typeof(int)) return unchecked((int)held);
        if (t == typeof(uint)) return unchecked((uint)held);
        if (t == typeof(long)) return held;
        if (t == typeof(ulong)) return unchecked((ulong)held);
        if (t == typeof(nint)) return unchecked((nint)held);
        if (t == typeof(nuint)) return unchecked((nuint)(ulong)held);

        return held == port._boundary.NullHandle ? null : port.Resolve(held);
    }

    /// <summary>Marshals a host result of a declared type back into the long stored in a register.</summary>
    /// <param name="result">The host method's return value.</param>
    /// <param name="declared">The method's declared return type.</param>
    /// <param name="port">The port interning a reference result.</param>
    /// <returns>The value the result marshals to.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="declared" /> or <paramref name="port" /> is <c>null</c>.
    /// </exception>
    public static long Out(object? result, Type declared, Port port)
    {
#if VMGUARDS
        if (declared is null) throw new ArgumentNullException(nameof(declared));
        if (port is null) throw new ArgumentNullException(nameof(port));
#endif

        var t = Nullable.GetUnderlyingType(declared) ?? declared;

        if (t == typeof(void)) return 0;

        if (t.IsEnum) return Convert.ToInt64(result);

        if (t == typeof(float)) return BitConverter.DoubleToInt64Bits((float)(result ?? 0f));
        if (t == typeof(double)) return BitConverter.DoubleToInt64Bits((double)(result ?? 0d));

        if (t == typeof(bool)) return (bool)(result ?? false) ? 1 : 0;
        if (t == typeof(char)) return (char)(result ?? '\0');
        if (t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(ushort) ||
            t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(nint))
            return Convert.ToInt64(result ?? 0L);
        if (t == typeof(ulong) || t == typeof(nuint))
            return unchecked((long)Convert.ToUInt64(result ?? 0UL));

        return result is null ? port._boundary.NullHandle : port.Intern(result);
    }

    /// <summary>Creates a register file in which every register reads as zero.</summary>
    /// <returns>The register file filled with zeroes.</returns>
    public long[] CreateRegisters()
    {
        return new long[_registers.RegisterCount];
    }

    internal long ReadRegister(long[] registers, int register)
    {
#if VMGUARDS
        if (registers is null) throw new ArgumentNullException(nameof(registers));
#endif

        var held = _registers.MaskFor((byte)register);
        var stored = registers[register];

        // The inverse is computed here because a field storing it beside the multiplier would form a pair that
        // identifies one product.
        var undoes = _registers.InvertMultiplier();

        return _registers.StepsAfterXor
            ? unchecked(((stored + held) ^ held) * undoes)
            : unchecked(((stored ^ held) - held) * undoes);
    }

    internal void WriteRegister(long[] registers, int register, long value)
    {
#if VMGUARDS
        if (registers is null) throw new ArgumentNullException(nameof(registers));
#endif

        var held = _registers.MaskFor((byte)register);
        var product = unchecked(value * _registers.Multiplier);

        registers[register] = _registers.StepsAfterXor
            ? unchecked((product ^ held) - held)
            : unchecked((product + held) ^ held);
    }

    /// <summary>Gets the register an entered method's argument at a position arrives in.</summary>
    /// <param name="index">The argument's position counted from zero.</param>
    /// <returns>The register number.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Occurs when the position is outside what a build takes in registers.
    /// </exception>
    public byte EntryArgument(int index)
    {
        return _registers.EntryArgument(index);
    }

    private long[] Arguments(long[] registers, int argBase)
    {
        var width = registers.Length - argBase;
        if (width < 0) width = 0;

        var arguments = new long[width];
        for (var at = 0; at < width; at++) arguments[at] = ReadRegister(registers, argBase + at);

        return arguments;
    }

    /// <summary>Binds the framework types this program tests and boxes against.</summary>
    /// <param name="types">The types by the index the compiled program uses.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="types" /> is <c>null</c>.</exception>
    public void Bind(Type[] types)
    {
        _types = types;
    }

    /// <summary>Reports whether a host call passes a run of cells in addition to the register file.</summary>
    /// <param name="index">The host call's index.</param>
    /// <returns><c>true</c> when the caller must fill or receive a run for it.</returns>
    public bool PassesRun(int index)
    {
        return _boundary.PassesRun(index);
    }

    /// <summary>Reports whether a run host call writes into the run and does not read it.</summary>
    /// <param name="index">The host call's index.</param>
    /// <returns><c>true</c> when the caller must write the run back into its memory afterwards.</returns>
    public bool WritesRun(int index)
    {
        return _boundary.WritesRun(index);
    }

    /// <summary>Registers a host call that passes a run of cells.</summary>
    /// <param name="index">The host call's index.</param>
    /// <param name="hostCall">The host call to make there.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="hostCall" /> is <c>null</c>.</exception>
    public void RegisterRun(int index, RunCall hostCall)
    {
#if VMGUARDS
        if (hostCall is null) throw new ArgumentNullException(nameof(hostCall));
#endif

        _runs[index] = hostCall;
    }

    /// <summary>Registers a host call at an index.</summary>
    /// <param name="index">The host call's index.</param>
    /// <param name="hostCall">The host call to make there.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="hostCall" /> is <c>null</c>.</exception>
    public void Register(int index, Call hostCall)
    {
#if VMGUARDS
        if (hostCall is null) throw new ArgumentNullException(nameof(hostCall));
#endif

        if (index < _boundary.FirstExternal)
        {
            _services[index] = hostCall;
            return;
        }

        var slot = index - _boundary.FirstExternal;
        if (slot >= _externals.Length) Array.Resize(ref _externals, slot + 1);
        _externals[slot] = hostCall;
    }

    /// <summary>Makes the host call registered at an index.</summary>
    /// <param name="index">The host call's index.</param>
    /// <param name="registers">The masked register file of the calling thread.</param>
    /// <param name="argBase">The register the callee's arguments start at.</param>
    /// <returns>The host call's result.</returns>
    /// <param name="cells">The unmasked cells of the run.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="registers" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Occurs when no host call is registered at the index.</exception>
    public long InvokeRun(int index, long[] registers, int argBase, long[] cells)
    {
#if VMGUARDS
            if (registers is null) throw new ArgumentNullException(nameof(registers));
            if (cells is null) throw new ArgumentNullException(nameof(cells));
            if (!CarriesRun(index))
                throw new InvalidOperationException($"HostCall {index} takes no run.");
            if (_runs[index] is null)
                throw new InvalidOperationException($"No run hostCall is registered at index {index}.");
#endif

        return _runs[index]!(this, Arguments(registers, argBase), cells);
    }

    /// <summary>Makes the host call registered at an index that passes no run.</summary>
    /// <param name="index">The host call's index.</param>
    /// <param name="registers">The masked register file of the calling thread.</param>
    /// <param name="argBase">The register the callee's arguments start at.</param>
    /// <returns>The host call's result.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="registers" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Occurs when no host call is registered at the index.</exception>
    public long Invoke(int index, long[] registers, int argBase)
    {
        if (PassesRun(index))
            throw new NotSupportedException(
                $"HostCall {index} takes a run of cells and was entered without one. A caller that reads its memory as "
                + "an image has no way to pass one yet and this is such a caller.");

        var service = index < _boundary.FirstExternal;
        var table = service ? _services : _externals;
        var slot = service ? index : index - _boundary.FirstExternal;
        var found = (uint)slot < (uint)table.Length ? table[slot] : null;

#if VMGUARDS
            if (registers is null) throw new ArgumentNullException(nameof(registers));
            if (found is null)
                throw new InvalidOperationException($"No hostCall is registered at index {index}.");
#endif

        // The index is the only way to match a fault to its host call because thunk names are chosen.
        try
        {
            return found!(this, Arguments(registers, argBase));
        }
        catch (NotSupportedException thrown)
        {
            throw new NotSupportedException($"HostCall {index}: {thrown.Message}", thrown);
        }
    }

    /// <summary>Reserves a slot for each entry of the masked constant pool without reading it.</summary>
    /// <param name="masked">The pool's entries. Each is still under its own mask.</param>
    /// <param name="seed">The seed each entry's mask derives from.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="masked" /> is <c>null</c>.</exception>
    public void StoreConstants(byte[][] masked, ulong seed)
    {
#if VMGUARDS
        if (masked is null) throw new ArgumentNullException(nameof(masked));
#endif

        lock (_gate)
        {
            _masked = masked;
            _maskedSeed = seed;
            for (var i = 0; i < masked.Length; i++) _slots.Add(null);
        }
    }

    /// <summary>Interns a real object and returns the handle that refers to it.</summary>
    /// <param name="o">The object to intern.</param>
    /// <returns>The handle the object already has or a new one. <c>NullHandle</c> for <c>null</c>.</returns>
    public long Intern(object? o)
    {
        if (o is null) return _boundary.NullHandle;

        lock (_gate)
        {
            if (_handles.TryGetValue(o, out var known)) return known;

            return Append(o);
        }
    }

    /// <summary>Places a constant in the next slot. Its handle is its position in the pool.</summary>
    /// <param name="constant">The constant to place.</param>
    /// <returns>The handle of the slot.</returns>
    public long Place(object constant)
    {
        lock (_gate)
        {
            return Append(constant);
        }
    }

    // An object keeps the handle of the first slot it was placed in.
    private long Append(object o)
    {
        _slots.Add(o);
        var handle = (long)(_slots.Count - 1) | _boundary.HandleTag;
        _handles.TryAdd(o, handle);

        return handle;
    }

    /// <summary>Resolves a handle back to the object it refers to.</summary>
    /// <param name="handle">The handle to resolve.</param>
    /// <returns>The interned object. <c>null</c> for <c>NullHandle</c>.</returns>
    /// <exception cref="IndexOutOfRangeException">Occurs when the handle is out of bounds.</exception>
    /// <exception cref="NotSupportedException">
    ///     Occurs when the reference is a pointer into heap memory. Such a dissolved object cannot be passed to the
    ///     host.
    /// </exception>
    public object? Resolve(long handle)
    {
        if (handle == _boundary.NullHandle) return null;
        // Keep this check outside `VMGUARDS`. Without it a heap pointer indexes the slot table and returns an unrelated
        // object.
        if (!IsHandle(handle))
            throw new NotSupportedException(
                $"Reference {handle} is a pointer into this program's own heap and not a handle into the object table. "
                + "It refers to an object this VM dissolved and the host cannot read.");

        var index = handle & ~_boundary.HandleTag;
        lock (_gate)
        {
            var held = _slots[(int)index];

            // Slot zero is the null one. A constant's entry is one below its slot.
            var at = (int)index - 1;
            if (held is not null || _masked is null || at < 0 || at >= _masked.Length) return held;

            // The unmasked string is kept because two reads of one literal must return the same object.
            held = Encoding.UTF8.GetString(
                Blocks.RollingBlockEncryption.MaskConstant(_masked[at], _maskedSeed, at));
            _slots[(int)index] = held;
            _handles.TryAdd(held, handle);

            return held;
        }
    }

    /// <summary>
    ///     Claims the right to run one guarded type's initializer and waits for any thread that is running it.
    /// </summary>
    /// <param name="guard">The guard id the compiled program has for that type.</param>
    /// <returns><c>true</c> when this caller must run the initializer.</returns>
    public bool Claim(long guard)
    {
        TypeInitializerGate gate;
        lock (_gates)
        {
            gate = _gates.TryGetValue(guard, out var existing)
                ? existing
                : _gates[guard] = new TypeInitializerGate();
        }

        Monitor.Enter(gate);
        if (gate.State == TypeInitializerGate.NotStarted)
        {
            gate.State = TypeInitializerGate.Running;
            return true;
        }

        // The initializer has finished or is running on this thread.
        Monitor.Exit(gate);
        return false;
    }

    /// <summary>Reports that a claimed initializer has finished and releases its gate.</summary>
    /// <param name="guard">The guard id the claim was made under.</param>
    /// <exception cref="InvalidOperationException">Occurs when no claim is outstanding for it.</exception>
    public void Complete(long guard)
    {
        TypeInitializerGate? gate;
        lock (_gates)
        {
            _gates.TryGetValue(guard, out gate);
        }

#if VMGUARDS
            if (gate is null)
                throw new InvalidOperationException(
                    $"Type initializer guard {guard} was completed without being claimed. The two "
                    + "halves of the protocol in the compiled program disagree.");
#endif

        gate!.State = TypeInitializerGate.Finished;
        Monitor.Exit(gate);
    }
}
