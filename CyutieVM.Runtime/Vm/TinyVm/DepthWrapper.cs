using CyutieVM.Core.Vm.Heap;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Serves wrappers that enter a method at a level.</summary>
public static class DepthWrapper
{
    private static DepthInterpreter? _interpreter;

    /// <summary>The member that reads the program if the build places a method at the host's own level.</summary>
    private static DepthInterpreter? _surface;
    private static byte[]? _blob;
    private static byte[] _keyMaterial = [];
    private static int _heapBase;
    private static DepthStack?[] _levels = [];

    private static object? _levelLock;
    private static long[]? _faultNames;
    private static long[]? _faultBits;
    private static int _variant;
    private static ShapeRun[]? _levelShapes;

    /// <summary>The interpreter of each level. <c>null</c> uses the one shared by all levels.</summary>
    private static DepthInterpreter[]? _levelInterpreters;

    private static int[] _externalIndices = [];
    private static Call[] _externalThunks = [];
    private static Type[] _externalTypes = [];

    /// <summary>Stores the levels and then runs the program normally.</summary>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="externalIndices">The opaque syscall indices the blob calls.</param>
    /// <param name="externalThunks">The host calls those indices resolve to in parallel order.</param>
    /// <param name="externalTypes">The framework types the program tests against by index.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="variant">How many shapes the regions are spread across.</param>
    /// <param name="shapes">The shapes this build built for the program.</param>
    /// <param name="arguments">What the program was started with. <c>null</c> if its entry declared none.</param>
    /// <param name="interpreterBlob">The interpreter's own bytes.</param>
    /// <param name="interpreterHeapBase">The interpreter's program break.</param>
    /// <param name="interpreterKeyMaterial">The portable bytes of the interpreter's key material.</param>
    /// <param name="hostCall">The syscall index given to the interpreter's call to a service.</param>
    /// <param name="fetching">The syscall index given to the interpreter's request for a region.</param>
    /// <param name="levelShapes">
    ///     The shapes a level runs the interpreter on. These are not the program's shapes.
    /// </param>
    /// <param name="stackedBlob">
    ///     The program a level below the outermost runs. <c>null</c> for the one every level shares.
    /// </param>
    /// <param name="surfaceBlob">
    ///     The member reading the program in a build that places a method at the host's own level. <c>null</c> in other
    ///     builds.
    /// </param>
    /// <param name="faultNames">
    ///     The name hash of each exception type. It is parallel to <paramref name="faultBits" />.
    /// </param>
    /// <param name="faultBits">Each of those types' raise bit.</param>
    /// <returns>The value the program left in its return address register.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    public static long Start(
        byte[] blob,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        int heapBase,
        byte[] keyMaterial,
        int variant,
        ShapeRun[] shapes,
        string[]? arguments,
        byte[] interpreterBlob,
        int interpreterHeapBase,
        byte[] interpreterKeyMaterial,
        int hostCall,
        int fetching,
        ShapeRun[]? levelShapes = null,
        byte[]? stackedBlob = null,
        byte[]? surfaceBlob = null,
        long[]? faultNames = null,
        long[]? faultBits = null)
    {
        Configure(
            interpreterBlob,
            interpreterHeapBase,
            interpreterKeyMaterial,
            hostCall,
            fetching,
            blob,
            heapBase,
            keyMaterial,
            variant,
            shapes,
            externalIndices,
            externalThunks,
            externalTypes,
            levelShapes,
            stackedBlob is null
                ? null
                : [new DepthInterpreter(
                    stackedBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching)],
            surfaceBlob,
            faultNames,
            faultBits);

        return ShapeHost.Run(
            blob, externalIndices, externalThunks, externalTypes, heapBase, keyMaterial, variant, shapes,
            arguments, faultNames, faultBits);
    }

    /// <summary>Stores what a level is built from without building one.</summary>
    /// <param name="interpreterBlob">The interpreter's own bytes.</param>
    /// <param name="interpreterHeapBase">The interpreter's program break.</param>
    /// <param name="interpreterKeyMaterial">The portable bytes of the interpreter's key material.</param>
    /// <param name="hostCall">The syscall index given to the interpreter's call to a service.</param>
    /// <param name="fetching">The syscall index given to the interpreter's request for a region.</param>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="variant">How many shapes the regions are spread across.</param>
    /// <param name="shapes">The shapes this build built for the program.</param>
    /// <param name="externalIndices">The opaque syscall indices the blob calls.</param>
    /// <param name="externalThunks">The host calls those indices resolve to in parallel order.</param>
    /// <param name="externalTypes">The framework types the program tests against by index.</param>
    /// <param name="levelShapes">
    ///     The shapes a level runs the interpreter on. These are not the program's shapes.
    /// </param>
    /// <param name="stacked">
    ///     The interpreters of the levels with the innermost first. <c>null</c> for the one every level shares.
    /// </param>
    /// <param name="surfaceBlob">
    ///     The member reading the program in a build that places a method at the host's own level. <c>null</c> in other
    ///     builds.
    /// </param>
    /// <param name="faultNames">
    ///     The name hash of each exception type. It is parallel to <paramref name="faultBits" />.
    /// </param>
    /// <param name="faultBits">Each of those types' raise bit.</param>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    public static void Configure(
        byte[] interpreterBlob,
        int interpreterHeapBase,
        byte[] interpreterKeyMaterial,
        int hostCall,
        int fetching,
        byte[] blob,
        int heapBase,
        byte[] keyMaterial,
        int variant,
        ShapeRun[]? shapes,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        ShapeRun[]? levelShapes = null,
        DepthInterpreter[]? stacked = null,
        byte[]? surfaceBlob = null,
        long[]? faultNames = null,
        long[]? faultBits = null)
    {
#if VMGUARDS
        if (interpreterBlob is null) throw new ArgumentNullException(nameof(interpreterBlob));
        if (interpreterKeyMaterial is null) throw new ArgumentNullException(nameof(interpreterKeyMaterial));
        if (blob is null) throw new ArgumentNullException(nameof(blob));
        if (keyMaterial is null) throw new ArgumentNullException(nameof(keyMaterial));
#endif

        // A level's shapes read the interpreter and the program's shapes read the program. They are built for different
        // sets and sealed under different schedules.
#if VMGUARDS
        if (levelShapes is not null && ReferenceEquals(levelShapes, shapes))
            throw new ArgumentException(
                "A level's shapes read the interpreter and the program's read the program. One array "
                + "cannot be both.",
                nameof(levelShapes));
#endif

        _interpreter = new DepthInterpreter(
            interpreterBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching);

        _surface = surfaceBlob is null
            ? null
            : new DepthInterpreter(
                surfaceBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching);
        _blob = blob;
        _heapBase = heapBase;
        _keyMaterial = keyMaterial;
        _variant = variant;
        _levelShapes = levelShapes;
        _levelInterpreters = stacked;
        _externalIndices = externalIndices;
        _externalThunks = externalThunks;
        _externalTypes = externalTypes;
        _levels = [];
        _faultNames = faultNames;
        _faultBits = faultBits;

        // A holder over a dissolved object re-enters through this delegate. Holders are created at host calls before it
        // is known whether the build has levels.
        ShapeLibraryHost.LevelEntry = new Func<int, object?[], Type[], Type, int, object?>(Enter);
    }

    /// <summary>Enters one method of the program at a level from a wrapper.</summary>
    /// <param name="entryAddress">The method's blob address.</param>
    /// <param name="arguments">The boxed arguments in declaration order.</param>
    /// <param name="argumentTypes">The declared types of the arguments in parallel order.</param>
    /// <param name="returnType">The declared return type. <c>typeof(void)</c> if there is none.</param>
    /// <param name="level">How many interpreters to put between the method and the variant.</param>
    /// <returns>The boxed result of the method. <c>null</c> for a void return.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any array argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the two arrays disagree.</exception>
    /// <exception cref="InvalidOperationException">
    ///     Occurs when the program has not started or no level was stored.
    /// </exception>
    public static object? Enter(
        int entryAddress, object?[] arguments, Type[] argumentTypes, Type returnType, int level)
    {
#if VMGUARDS
            if (arguments is null) throw new ArgumentNullException(nameof(arguments));
            if (argumentTypes is null) throw new ArgumentNullException(nameof(argumentTypes));
            if (returnType is null) throw new ArgumentNullException(nameof(returnType));
            if (arguments.Length != argumentTypes.Length)
                throw new ArgumentException(
                    "An entered method's arguments and their declared types are parallel.", nameof(argumentTypes));
#endif
        ResolveCaller(out _, out _, out _, out var port, out _);

        var words = new long[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
            words[i] = Port.Out(arguments[i], argumentTypes[i], port);

        var answer = EnterFlat(entryAddress, words, level);
        if (returnType == typeof(void)) return null;

        return Port.In(port, answer, returnType);
    }

    /// <summary>Enters one method of the program at a level with its arguments as plain values.</summary>
    /// <param name="entryAddress">The method's blob address.</param>
    /// <param name="arguments">The arguments as the machine holds them in declaration order.</param>
    /// <param name="level">How many interpreters to put between the method and the variant.</param>
    /// <returns>The method's result as one value.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="arguments" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    ///     Occurs when the program has not started or no level was stored.
    /// </exception>
    public static long EnterFlat(int entryAddress, long[] arguments, int level)
    {
#if VMGUARDS
            if (arguments is null) throw new ArgumentNullException(nameof(arguments));
#endif
        ResolveCaller(out var caller, out var bias, out var cells, out var services, out var heap);
        var stack = GetLevel(level);

        // The new boundary shares the objects of the running program because a handle refers to the same object at both
        // levels.
        var below = new Port(services);

        below.Heap = heap;
        ServiceSet.Bind(below, _externalTypes);
        for (var i = 0; i < _externalIndices.Length; i++)
            below.Register(_externalIndices[i], _externalThunks[i]);

        ShapeHost.BindFaults(below, _faultNames, _faultBits);

        return DepthCall.Enter(caller, bias, cells, stack, below, entryAddress, arguments);
    }

    private static void ResolveCaller(
        out Space caller, out long bias, out int cells, out Port services, out HeapCollector? heap)
    {
        if (LevelRun.Current() is { } run)
        {
            caller = run.Space;
            bias = run.Bias;
            cells = run.Cells;
            services = run.Services;
            heap = run.Heap;
            return;
        }

        if (ShapeHost.Resident is { } resident && ShapeHost.ResidentPort is { } held)
        {
            caller = resident.AddressSpace;
            bias = 0;
            cells = resident.Cells;
            services = held;
            heap = held.Heap;
            return;
        }

        throw new InvalidOperationException(
            "This program has not started and there is nothing to enter. A call into the blob is a call back into a "
            + "run that is already under way.");
    }

    private static DepthStack GetLevel(int level)
    {
        if (_interpreter is null || _blob is null)
            throw new InvalidOperationException(
                "This build placed nothing at a level and there is no interpreter to put between a method and the "
                + "variant.");

        Interlocked.CompareExchange(ref _levelLock, new object(), null);
        lock (_levelLock!)
        {
            if (_levels.Length <= level)
            {
                var grown = new DepthStack?[level + 1];
                Array.Copy(_levels, grown, _levels.Length);
                _levels = grown;
            }

            // The running program's unwrapping is reused because a second one would decode the region a secret guards
            // differently. A method at the host's own level is read by the surface member and a deeper one by the
            // entered member.
            var member = level == 1 && _surface is not null ? _surface : _interpreter;

            return _levels[level] ??= new DepthStack(
                _blob, _heapBase, _keyMaterial, member, level, _variant, _levelShapes,
                ShapeHost.ResidentDecryptor ?? LevelRun.Current()?.Decryptor, _levelInterpreters);
        }
    }
}
