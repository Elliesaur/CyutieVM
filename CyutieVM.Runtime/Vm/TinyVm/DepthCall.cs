namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Runs one method of a program at depth on the state the program already has.</summary>
internal static class DepthCall
{
    /// <summary>
    ///     Enters one method of the program at depth. The bias is added to every cell of the caller that is read or
    ///     written.
    /// </summary>
    internal static long Enter(
        Space caller, long bias, int cells,
        DepthStack stack, Port below, int entryAddress, long[] arguments)
    {
#if VMGUARDS
        if (caller is null) throw new ArgumentNullException(nameof(caller));
        if (stack is null) throw new ArgumentNullException(nameof(stack));
        if (below is null) throw new ArgumentNullException(nameof(below));
        if (arguments is null) throw new ArgumentNullException(nameof(arguments));
#endif

        // The whole address space is passed to let a pointer into a frame resolve at depth. Nothing below the frame
        // ceiling is written back because the caller still uses it.
        return stack.RunEntry(below, entryAddress, caller, bias, cells, arguments);
    }
}
