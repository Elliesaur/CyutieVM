namespace CyutieVM.Core.Vm;

/// <summary>Provides the numbers that identify host calls and encode references for one build.</summary>
public sealed class BoundaryLayout
{
    private readonly int[] _hostCalls;

    private BoundaryLayout(int firstExternal, int handleTagBit, int[] hostCalls)
    {
#if VMGUARDS
        if (hostCalls is null) throw new ArgumentNullException(nameof(hostCalls));
        if (hostCalls.Length != 11) throw new ArgumentException("Eleven hostCalls are named.", nameof(hostCalls));
        if (firstExternal < 16) throw new ArgumentOutOfRangeException(nameof(firstExternal));
        if (handleTagBit is < 1 or > 62) throw new ArgumentOutOfRangeException(nameof(handleTagBit));
#endif

#if VMGUARDS
        foreach (var hostCall in hostCalls)
            if (hostCall < 1 || hostCall >= firstExternal)
                throw new ArgumentOutOfRangeException(nameof(hostCalls));
#endif

        _hostCalls = hostCalls;
        FirstExternal = firstExternal;
        HandleTag = 1L << handleTagBit;
    }

    /// <summary>Gets the numbers every build runs under.</summary>
    public static BoundaryLayout Canonical { get; } = new(1024, 62, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]);

    /// <summary>Gets the first index a resolved external thunk can occupy.</summary>
    public int FirstExternal { get; }

    /// <summary>Gets the host call that materializes the exception a synthesized fault names.</summary>
    public int MakeException => _hostCalls[0];

    /// <summary>Gets the host call that performs one floating point operation.</summary>
    public int FloatArithmetic => _hostCalls[1];

    /// <summary>Gets the host call that claims and releases a type initializer's gate.</summary>
    public int TypeInitializerOnce => _hostCalls[2];

    /// <summary>Gets the host call that tests whether a reference is an instance of a framework type.</summary>
    public int TypeTest => _hostCalls[3];

    /// <summary>Gets the host call that makes the host's own box of a framework value and reads one back.</summary>
    public int BoxFramework => _hostCalls[4];

    /// <summary>Gets the host call that builds a host array from the values in the registers.</summary>
    public int MakeArray => _hostCalls[5];

    /// <summary>Gets the host call that returns the character count of a host string.</summary>
    public int TextLength => _hostCalls[6];

    /// <summary>Gets the host call that builds a host string from a run of cells.</summary>
    public int TextOut => _hostCalls[7];

    /// <summary>Gets the host call that reads a host string into a run of cells.</summary>
    public int TextIn => _hostCalls[8];

    /// <summary>Gets the host call that derives a key from a run of cells and binds it to a region.</summary>
    public int BindSecret => _hostCalls[9];

    /// <summary>Gets the host call that derives a key from a host string and binds it to a region.</summary>
    public int BindSecretText => _hostCalls[10];

    /// <summary>Gets which argument register a run host call reads its first cell's address from.</summary>
    public int RunAddress => 0;

    /// <summary>Gets which argument register a run host call reads its length from.</summary>
    public int RunLength => 1;

    /// <summary>Gets the bit that distinguishes a handle into a port from a pointer into heap memory.</summary>
    public long HandleTag { get; }

    /// <summary>
    ///     Gets the reserved handle that always means the null reference. It never refers to a real object.
    /// </summary>
    public long NullHandle => 0;

    /// <summary>Gets the first handle a real interned object can occupy.</summary>
    public long FirstObjectHandle => 1 | HandleTag;

    /// <summary>Reads the boundary numbers a build runs under.</summary>
    /// <param name="buildSeed">The seed the rest of the build is chosen from.</param>
    /// <returns>That build's numbers.</returns>
    public static BoundaryLayout FromSeed(ulong buildSeed)
    {
        return Canonical;
    }

    /// <summary>Reads a numbering in which every host call is moved by a shift of the canonical one.</summary>
    /// <param name="by">How far each host call moves.</param>
    /// <returns>The numbering.</returns>
    public static BoundaryLayout FromShift(int by)
    {
        var moved = new int[Canonical._hostCalls.Length];
        for (var at = 0; at < moved.Length; at++) moved[at] = Canonical._hostCalls[at] + by;

        return new BoundaryLayout(Canonical.FirstExternal, 62, moved);
    }

    /// <summary>Reports whether a reference is a handle to an interned object.</summary>
    /// <param name="reference">The reference to classify.</param>
    /// <returns><c>true</c> when it is a handle into a port.</returns>
    public bool IsHandle(long reference)
    {
        return (reference & HandleTag) != 0;
    }

    /// <summary>Reports whether a host call passes a run of cells in addition to the register file.</summary>
    /// <param name="index">The host call's index.</param>
    /// <returns><c>true</c> when the caller must fill or receive a run for it.</returns>
    public bool PassesRun(int index)
    {
        return index == TextOut || index == TextIn || index == BindSecret;
    }

    /// <summary>Reports whether a run host call writes into the run without reading it.</summary>
    /// <param name="index">The host call's index.</param>
    /// <returns><c>true</c> when the caller must write the run back into its memory afterwards.</returns>
    public bool WritesRun(int index)
    {
        return index == TextIn;
    }
}
