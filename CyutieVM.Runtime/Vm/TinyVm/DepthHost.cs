namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Runs one whole virtualized program inside another.</summary>
public static class DepthHost
{
    /// <summary>Runs a program at depth and keeps what a deeper level is built from.</summary>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="externalIndices">The opaque syscall indices the blob calls.</param>
    /// <param name="externalThunks">The host calls those indices resolve to in parallel order.</param>
    /// <param name="externalTypes">The framework types the program tests against by index.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="interpreterBlob">The interpreter's own bytes.</param>
    /// <param name="interpreterHeapBase">The interpreter's program break.</param>
    /// <param name="interpreterKeyMaterial">The portable bytes of the interpreter's key material.</param>
    /// <param name="hostCall">The syscall index given to the interpreter's call to a service.</param>
    /// <param name="fetching">The syscall index given to the interpreter's request for a region.</param>
    /// <param name="depth">How many interpreters to stack. 1 runs the program inside a single interpreter.</param>
    /// <param name="variant">How many shapes each level's interpreter is spread across. At least one.</param>
    /// <param name="shapes">The shapes this build built for the interpreter's own set.</param>
    /// <param name="stackedBlob">
    ///     The program that a level below the outermost runs. <c>null</c> uses the one shared by all levels.
    /// </param>
    /// <param name="surfaceBlob">
    ///     The member that reads the program in a build that places a method at the host's own level. <c>null</c> in
    ///     other builds.
    /// </param>
    /// <param name="faultNames">
    ///     The name hash of each exception type. It is parallel to <paramref name="faultBits" />.
    /// </param>
    /// <param name="faultBits">Each of those types' raise bit.</param>
    /// <returns>The value the program one level down left in its return address register.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any argument is <c>null</c>.</exception>
    public static long RunLevel(
        byte[] blob,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        int heapBase,
        byte[] keyMaterial,
        byte[] interpreterBlob,
        int interpreterHeapBase,
        byte[] interpreterKeyMaterial,
        int hostCall,
        int fetching,
        int depth,
        int variant = 1,
        ShapeRun[]? shapes = null,
        byte[]? stackedBlob = null,
        byte[]? surfaceBlob = null,
        long[]? faultNames = null,
        long[]? faultBits = null)
    {
#if VMGUARDS
        if (interpreterBlob is null) throw new ArgumentNullException(nameof(interpreterBlob));
        if (interpreterKeyMaterial is null) throw new ArgumentNullException(nameof(interpreterKeyMaterial));
#endif

        DepthWrapper.Configure(
            interpreterBlob,
            interpreterHeapBase,
            interpreterKeyMaterial,
            hostCall,
            fetching,
            blob,
            heapBase,
            keyMaterial,
            variant,
            null,
            externalIndices,
            externalThunks,
            externalTypes,
            shapes,
            stackedBlob is null
                ? null
                : [new DepthInterpreter(
                    stackedBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching)],
            surfaceBlob,
            faultNames,
            faultBits);

        return RunStacked(
            blob, externalIndices, externalThunks, externalTypes, heapBase, keyMaterial,
            interpreterBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching,
            depth, variant, shapes, stackedBlob, faultNames, faultBits);
    }

    /// <summary>Runs a program one level down inside an interpreter that is itself a program.</summary>
    /// <param name="blob">The bytes of the virtualized program.</param>
    /// <param name="externalIndices">The opaque syscall indices the blob calls.</param>
    /// <param name="externalThunks">The host calls those indices resolve to in parallel order.</param>
    /// <param name="externalTypes">The framework types the program tests against by index.</param>
    /// <param name="heapBase">The program break. It encodes the size of the static region.</param>
    /// <param name="keyMaterial">
    ///     The portable bytes of the mark and build secret that this program's keys derive from.
    /// </param>
    /// <param name="interpreterBlob">The interpreter's own bytes.</param>
    /// <param name="interpreterHeapBase">The interpreter's program break.</param>
    /// <param name="interpreterKeyMaterial">The portable bytes of the interpreter's key material.</param>
    /// <param name="hostCall">The syscall index given to the interpreter's call to a service.</param>
    /// <param name="fetching">The syscall index given to the interpreter's request for a region.</param>
    /// <param name="depth">How many interpreters to stack. 1 runs the program inside a single interpreter.</param>
    /// <param name="variant">How many shapes each level's interpreter is spread across. At least one.</param>
    /// <param name="shapes">The shapes this build built for the interpreter's own set.</param>
    /// <param name="stackedBlob">
    ///     The program that a level below the outermost runs. <c>null</c> uses the one shared by all levels.
    /// </param>
    /// <param name="surfaceBlob">Must be <c>null</c> here because this entry places no method.</param>
    /// <param name="faultNames">
    ///     The name hash of each exception type. It is parallel to <paramref name="faultBits" />.
    /// </param>
    /// <param name="faultBits">Each of those types' raise bit.</param>
    /// <returns>The value the program one level down left in its return address register.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when <paramref name="depth" /> is below one.</exception>
    /// <exception cref="NotSupportedException">Occurs when the program one level down ends its run early.</exception>
    public static long Run(
        byte[] blob,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        int heapBase,
        byte[] keyMaterial,
        byte[] interpreterBlob,
        int interpreterHeapBase,
        byte[] interpreterKeyMaterial,
        int hostCall,
        int fetching,
        int depth,
        int variant = 1,
        ShapeRun[]? shapes = null,
        byte[]? stackedBlob = null,
        byte[]? surfaceBlob = null,
        long[]? faultNames = null,
        long[]? faultBits = null)
    {
        // This argument must be absent here. It is checked because an unused argument is where an anti-debug check
        // could hide.
#if VMGUARDS
        if (surfaceBlob is not null)
            throw new ArgumentException(
                "This payload must be absent. A whole program at depth has no member that would read it.",
                nameof(surfaceBlob));
#endif

#if VMGUARDS
        if (externalIndices is null) throw new ArgumentNullException(nameof(externalIndices));
        if (externalThunks is null) throw new ArgumentNullException(nameof(externalThunks));
        if (externalTypes is null) throw new ArgumentNullException(nameof(externalTypes));
        if (interpreterBlob is null) throw new ArgumentNullException(nameof(interpreterBlob));
        if (interpreterKeyMaterial is null) throw new ArgumentNullException(nameof(interpreterKeyMaterial));
#endif

        DepthWrapper.Configure(
            interpreterBlob,
            interpreterHeapBase,
            interpreterKeyMaterial,
            hostCall,
            fetching,
            blob,
            heapBase,
            keyMaterial,
            variant,
            null,
            externalIndices,
            externalThunks,
            externalTypes,
            shapes,
            stackedBlob is null
                ? null
                : [new DepthInterpreter(
                    stackedBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching)],
            null,
            faultNames,
            faultBits);

        return RunStacked(
            blob, externalIndices, externalThunks, externalTypes, heapBase, keyMaterial,
            interpreterBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching,
            depth, variant, shapes, stackedBlob, faultNames, faultBits);
    }

    private static long RunStacked(
        byte[] blob,
        int[] externalIndices,
        Call[] externalThunks,
        Type[] externalTypes,
        int heapBase,
        byte[] keyMaterial,
        byte[] interpreterBlob,
        int interpreterHeapBase,
        byte[] interpreterKeyMaterial,
        int hostCall,
        int fetching,
        int depth,
        int variant,
        ShapeRun[]? shapes,
        byte[]? stackedBlob,
        long[]? faultNames,
        long[]? faultBits)
    {
        // The interpreter every level shares unless a build supplied a stacked one.
        var outer = new DepthInterpreter(
            interpreterBlob, interpreterHeapBase, interpreterKeyMaterial, hostCall, fetching);

        var stack = new DepthStack(
            blob,
            heapBase,
            keyMaterial,
            outer,
            depth,
            variant,
            shapes,
            null,
            stackedBlob is null
                ? null
                : [new DepthInterpreter(
                    stackedBlob, outer.HeapBase, outer.KeyMaterial, outer.HostCall, outer.FetchCall)]);

        if (ShapeHost.PendingHeap is { } armed)
        {
            ShapeHost.PendingHeap = null;
            stack.UseHeap(armed);
        }

        var drawSeed = keyMaterial.Length == 0 ? 0UL : SeedRecovery.DiversificationSeed(keyMaterial);
        var below = DepthStack.CreateServices(
            RegisterLayout.FromSeed(drawSeed), externalTypes, BoundaryLayout.FromSeed(drawSeed));
        for (var i = 0; i < externalIndices.Length; i++)
            below.Register(externalIndices[i], externalThunks[i]);

        // The boundary is filled from the program's pool only because all handles belong to the program.
        below.StoreConstants(stack.Constants, stack.ConstantSeed);

        ShapeHost.BindFaults(below, faultNames, faultBits);

        return stack.Run(below, stack.Entry, []);
    }
}
