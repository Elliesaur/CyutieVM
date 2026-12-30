namespace CyutieVM.Core.Vm;

/// <summary>Calls into the host with arguments the boundary has already decoded.</summary>
/// <param name="port">The host state the host call reads types and interns objects through.</param>
/// <param name="arguments">The callee's plain arguments with the first at index zero.</param>
/// <returns>The result of the host call. The caller stores it in the return address register.</returns>
public delegate long Call(Port port, long[] arguments);
