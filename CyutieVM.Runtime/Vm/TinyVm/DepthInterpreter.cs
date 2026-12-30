namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>An interpreter compiled into bytecode.</summary>
public sealed class DepthInterpreter
{
    /// <summary>
    ///     Initializes a new instance with one compiled interpreter and the indices its compile assigned.
    /// </summary>
    /// <param name="blob">The interpreter's own bytes.</param>
    /// <param name="heapBase">The program break of the interpreter. It encodes the number of static cells.</param>
    /// <param name="keyMaterial">The portable bytes of the mark and build secret its keys derive from.</param>
    /// <param name="hostCall">The syscall index the compile gave to its call to a service.</param>
    /// <param name="fetching">The syscall index the compile gave to its request for a region.</param>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="blob" /> or <paramref name="keyMaterial" /> is <c>null</c>.
    /// </exception>
    public DepthInterpreter(byte[] blob, int heapBase, byte[] keyMaterial, int hostCall, int fetching)
    {
        Blob = blob;
        HeapBase = heapBase;
        KeyMaterial = keyMaterial;
        HostCall = hostCall;
        FetchCall = fetching;
    }

    /// <summary>Gets the interpreter's own bytes.</summary>
    public byte[] Blob { get; }

    /// <summary>Gets the program break. It encodes how many static cells the interpreter has.</summary>
    public int HeapBase { get; }

    /// <summary>Gets the portable bytes of the mark and build secret its keys derive from.</summary>
    public byte[] KeyMaterial { get; }

    /// <summary>Gets the syscall index the compile gave to its call to a service.</summary>
    public int HostCall { get; }

    /// <summary>Gets the syscall index the compile gave to its request for a region.</summary>
    public int FetchCall { get; }
}
