namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Stores an interleaved program that a library's exported methods are entered into.</summary>
public static class ShapeLibraryHost
{
    /// <summary><c>null</c> if nothing was placed at a level.</summary>
    internal static Func<int, object?[], Type[], Type, int, object?>? LevelEntry;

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
        ShapeHost.Start(
            blob, externalIndices, externalThunks, externalTypes, heapBase, keyMaterial, variant, shapes,
            faultNames, faultBits);
    }

    /// <summary>Enters the stored program at an exported method's address.</summary>
    /// <param name="entryAddress">The exported method's blob address.</param>
    /// <param name="arguments">The boxed arguments in declaration order.</param>
    /// <param name="argumentTypes">The declared types of the arguments in parallel order.</param>
    /// <param name="returnType">The declared return type. <c>typeof(void)</c> if there is none.</param>
    /// <returns>The boxed result of the method. <c>null</c> for a void return.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any array argument is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Occurs when the program has not started.</exception>
    public static object? Enter(
        int entryAddress, object?[] arguments, Type[] argumentTypes, Type returnType)
    {
#if VMGUARDS
            if (arguments is null) throw new ArgumentNullException(nameof(arguments));
            if (argumentTypes is null) throw new ArgumentNullException(nameof(argumentTypes));
            if (returnType is null) throw new ArgumentNullException(nameof(returnType));
#endif
        var variant = ShapeHost.Resident
                    ?? throw new InvalidOperationException(
                        "This program has not started and there is no variant to enter.");
        var port = ShapeHost.ResidentPort!;

        var state = variant.CreateState();
        for (var i = 0; i < arguments.Length; i++)
            port.WriteRegister(state.registers, port.EntryArgument(i), Port.Out(arguments[i], argumentTypes[i], port));

        var result = variant.Run(state, entryAddress);
        if (returnType == typeof(void)) return null;

        return Port.In(port, result, returnType);
    }

    /// <summary>Re-enters the stored program at an address and at the level that the address belongs to.</summary>
    /// <param name="entryAddress">The method's blob address.</param>
    /// <param name="arguments">The boxed arguments in declaration order.</param>
    /// <param name="argumentTypes">The declared types of the arguments in parallel order.</param>
    /// <param name="returnType">The declared return type. <c>typeof(void)</c> if there is none.</param>
    /// <param name="level">How many interpreters lie between that address and the variant.</param>
    /// <returns>The boxed result of the method. <c>null</c> for a void return.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any array argument is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Occurs when the program has not started.</exception>
    public static object? Resume(
        int entryAddress, object?[] arguments, Type[] argumentTypes, Type returnType, int level)
    {
        return level > 0 && LevelEntry is { } deeper
            ? deeper(entryAddress, arguments, argumentTypes, returnType, level)
            : Enter(entryAddress, arguments, argumentTypes, returnType);
    }

    /// <summary>Keeps the object at an address alive for as long as the host refers to it.</summary>
    internal static void Keep(long address, int level)
    {
        var heap = level == 0 ? ShapeHost.ResidentPort?.Heap : LevelRun.Current()?.Heap;
        heap?.Keep(address);
    }
}
