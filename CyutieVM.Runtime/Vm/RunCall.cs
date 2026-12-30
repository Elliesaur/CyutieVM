namespace CyutieVM.Core.Vm;

/// <summary>Calls the host with a run of cells in addition to the arguments.</summary>
/// <param name="port">The host state used to read types and intern objects.</param>
/// <param name="arguments">The unmasked arguments of the callee. The first is at index zero.</param>
/// <param name="cells">
///     The unmasked cells of the run. They are read from the caller's memory before the call for a run going out and
///     written back after it for a run coming in.
/// </param>
/// <returns>The result. The caller stores it in the return address register.</returns>
public delegate long RunCall(Port port, long[] arguments, long[] cells);
