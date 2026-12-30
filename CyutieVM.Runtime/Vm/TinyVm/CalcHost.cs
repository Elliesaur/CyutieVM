using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Runs one of the runtime's own calcs at a level from a separate blob.</summary>
public static class CalcHost
{
    private static byte[]? _blob;
    private static int _heapBase;
    private static byte[] _keyMaterial = [];
    private static int[] _addresses = [];
    private static int _level;
    private static DepthInterpreter? _interpreter;
    private static DepthStack? _stack;
    private static ShapeRun[]? _shapes;
    private static DepthInterpreter[]? _levelInterpreters;

    /// <summary>Whether this thread is already inside a calc. A calc must not nest.</summary>
    [ThreadStatic] private static bool _entering;

    /// <summary>Stores the calcs this build offloaded. The level they run at is not built yet.</summary>
    /// <param name="blob">The bytes of the calcs' program.</param>
    /// <param name="heapBase">The program break of that program. It encodes the number of static cells.</param>
    /// <param name="keyMaterial">The portable bytes of the secret its keys derive from.</param>
    /// <param name="addresses">The entry address of each offloaded calc in the order the build named them.</param>
    /// <param name="level">How many interpreters to put between a calc and the machine.</param>
    /// <param name="interpreterBlob">The interpreter's own bytes.</param>
    /// <param name="interpreterHeapBase">The interpreter's program break.</param>
    /// <param name="interpreterKeyMaterial">The portable bytes of the interpreter's key material.</param>
    /// <param name="hostCall">The syscall index given to the interpreter's call to a service.</param>
    /// <param name="fetching">The syscall index given to the interpreter's request for a region.</param>
    /// <param name="stackedBlob">The interpreter below the outermost one. <c>null</c> if the level is one deep.</param>
    /// <param name="shapes">
    ///     The shapes this level runs its interpreter on. They are built for the set the interpreter is written in.
    /// </param>
    /// <exception cref="ArgumentNullException">Occurs when any required reference argument is <c>null</c>.</exception>
    public static void Configure(
        byte[] blob,
        int heapBase,
        byte[] keyMaterial,
        int[] addresses,
        int level,
        byte[] interpreterBlob,
        int interpreterHeapBase,
        byte[] interpreterKeyMaterial,
        int hostCall,
        int fetching,
        byte[]? stackedBlob = null,
        ShapeRun[]? shapes = null)
    {
#if VMGUARDS
        if (blob is null) throw new ArgumentNullException(nameof(blob));
        if (keyMaterial is null) throw new ArgumentNullException(nameof(keyMaterial));
        if (addresses is null) throw new ArgumentNullException(nameof(addresses));
        if (interpreterBlob is null) throw new ArgumentNullException(nameof(interpreterBlob));
        if (interpreterKeyMaterial is null)
            throw new ArgumentNullException(nameof(interpreterKeyMaterial));
#endif

        _blob = blob;
        _heapBase = heapBase;
        _keyMaterial = keyMaterial;
        _addresses = addresses;
        _level = level;
        _interpreter = new DepthInterpreter(
            interpreterBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching);
        _levelInterpreters = stackedBlob is null
            ? null
            : [new DepthInterpreter(
                stackedBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching)];
        _shapes = shapes;
        _stack = null;
    }

    /// <summary>Runs one offloaded calc at its level and returns its result.</summary>
    /// <param name="ordinal">The index of the calc in the order the build named them.</param>
    /// <param name="arguments">The arguments in declaration order. Each is widened to 64 bits.</param>
    /// <returns>What the calc left in its return address register.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="arguments" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Occurs when this build has no calcs.</exception>
    public static long Enter(int ordinal, long[] arguments)
    {
#if VMGUARDS
        if (arguments is null) throw new ArgumentNullException(nameof(arguments));
#endif
        if (_blob is null || _interpreter is null)
            throw new InvalidOperationException(
                "This build offloaded no calc and there is no program at a level to enter.");

        if (_entering)
            throw new NotSupportedException(
                $"Calc {ordinal} is reached while running a calc at a level. It cannot be offloaded because the level "
                + "would call the body it was built to run.");

        _entering = true;
        try
        {
            return Run(ordinal, arguments);
        }
        finally
        {
            _entering = false;
        }
    }

    private static long Run(int ordinal, long[] arguments)
    {
        var stack = _stack ??= new DepthStack(
            _blob!, _heapBase, _keyMaterial, _interpreter!, _level, shapes: _shapes,
            stacked: _levelInterpreters);

        var below = DepthStack.CreateServices(RegisterLayout.Canonical, [], BoundaryLayout.Canonical);
        below.StoreConstants(stack.Constants, stack.ConstantSeed);

        return stack.Run(below, _addresses[ordinal], arguments);
    }
}
