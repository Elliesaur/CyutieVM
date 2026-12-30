using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Dispatch;
using CyutieVM.Core.Vm.Heap;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>
///     Runs a whole program on a variant of shapes. Each region is materialized when control first reaches it.
/// </summary>
public static class ShapeHost
{
    private static int _entry;

    /// <summary>
    ///     Gets or sets the collected heap for the next variant started. <c>null</c> means bump allocation.
    /// </summary>
    internal static HeapCollector? PendingHeap { get; set; }

    /// <summary><c>null</c> before the program starts.</summary>
    internal static ShapeRunner? Resident { get; private set; }

    /// <summary><c>null</c> before the program starts.</summary>
    internal static Port? ResidentPort { get; private set; }

    /// <summary><c>null</c> if the program's regions are not wrapped.</summary>
    internal static RollingBlockEncryption? ResidentDecryptor { get; private set; }

    /// <summary>Runs a virtualized program across a variant of shapes.</summary>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="externalIndices">The opaque syscall indices the blob calls.</param>
    /// <param name="externalThunks">The host calls those indices resolve to in parallel order.</param>
    /// <param name="externalTypes">The framework types the program tests against by index.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="variant">How many shapes the regions are spread across.</param>
    /// <param name="shapes">The shapes this build built with one per variant slot.</param>
    /// <param name="arguments">What the program was started with. <c>null</c> if its entry declared none.</param>
    /// <param name="faultNames">
    ///     The name hash of each exception type. It is parallel to <paramref name="faultBits" />.
    /// </param>
    /// <param name="faultBits">Each of those types' raise bit.</param>
    /// <returns>The value left in the return address register at halt.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="blob" /> is <c>null</c>.</exception>
    public static long Run(
        byte[] blob,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        int heapBase,
        byte[] keyMaterial,
        int variant,
        ShapeRun[]? shapes,
        string[]? arguments = null,
        long[]? faultNames = null,
        long[]? faultBits = null)
    {
        Start(blob, externalIndices, externalThunks, externalTypes, heapBase, keyMaterial, variant, shapes,
            faultNames, faultBits);

        if (arguments is null) return Resident!.Run(_entry);

        var placed = new long[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
            placed[i] = Port.Out(arguments[i], typeof(string), ResidentPort!);

        return Resident!.Enter(_entry, [Resident.WriteArray(placed)]);
    }

    internal static void BindFaults(Port port, long[]? names, long[]? bits)
    {
        if (names is null || bits is null || names.Length == 0) return;

        var table = new Dictionary<long, long>(names.Length);
        for (var at = 0; at < names.Length && at < bits.Length; at++) table[names[at]] = bits[at];

        port.BindFaults(table);
    }

    /// <summary>Builds the variant for one virtualized program and stores it without running it.</summary>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="externalIndices">The opaque syscall indices the blob calls.</param>
    /// <param name="externalThunks">The host calls those indices resolve to in parallel order.</param>
    /// <param name="externalTypes">The framework types the program tests against by index.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="variant">How many shapes the regions are spread across.</param>
    /// <param name="shapes">The shapes this build built with one per variant slot.</param>
    /// <param name="faultNames">
    ///     The name hash of each exception type. It is parallel to <paramref name="faultBits" />.
    /// </param>
    /// <param name="faultBits">Each of those types' raise bit.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="blob" /> is <c>null</c>.</exception>
    public static void Start(
        byte[] blob,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        int heapBase,
        byte[] keyMaterial,
        int variant,
        ShapeRun[]? shapes,
        long[]? faultNames,
        long[]? faultBits)
    {
#if VMGUARDS
        if (blob is null) throw new ArgumentNullException(nameof(blob));
#endif

        var seed = keyMaterial.Length == 0 ? 0UL : SeedRecovery.DiversificationSeed(keyMaterial);

        var map = keyMaterial.Length == 0
            ? null
            : KeyedDispatch.FromSeed(seed, KeyedDispatch.DefaultTableCount);

        var (words, destinationOffsets, sourceOffsets, destinationLiterals, sourceLiterals,
            entry, regions, encrypted, chained, renewable, secret, constants) =
            BlobLoader.LoadFlat(blob, seed, map);

        var draw = RegisterLayout.FromSeed(seed);
        var memory = MemoryMap.FromSeed(seed);
        var port = new Port(draw, BoundaryLayout.FromSeed(seed));
        ServiceSet.Bind(port, externalTypes);
        for (var i = 0; i < externalIndices.Length; i++)
            port.Register(externalIndices[i], externalThunks[i]);

        port.StoreConstants(constants, seed);
        BindFaults(port, faultNames, faultBits);

        var heap = PendingHeap;
        PendingHeap = null;
        var cells = memory.DefaultCells + (heapBase - memory.HeapBase) + (heap?.Cells ?? 0);
        port.Heap = heap;

        var decryptor = encrypted is null
            ? null
            : RollingBlockEncryption.OverRegions(encrypted, seed, chained!, renewable);

        if (decryptor is not null && secret.Regions.Length > 0)
            SecretService.RegisterInto(port, decryptor, seed, secret.Regions, secret.Rounds);

        ResidentPort = port;
        ResidentDecryptor = decryptor;
        _entry = entry;
        Resident = new ShapeRunner(
            words,
            destinationOffsets,
            sourceOffsets,
            destinationLiterals,
            sourceLiterals,
            regions,
            seed,
            variant,
            draw,
            memory,
            cells,
            heapBase,
            decryptor,
            map,
            port,
            shapes,
            constants,
            heap);
    }
}
