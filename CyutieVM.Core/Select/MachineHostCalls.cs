using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Select;

/// <summary>Contains what a written body needs to call the host.</summary>
internal sealed record MachineHostCalls(
    IReadOnlyList<CilInstruction> Boundary,
    IMethodDescriptor Cross);
