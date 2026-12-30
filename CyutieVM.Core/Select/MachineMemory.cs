using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Select;

/// <summary>Contains what a written body needs to access the machine's memory.</summary>
internal sealed record MachineMemory(
    IReadOnlyList<CilInstruction> Band,
    IReadOnlyList<CilInstruction> Frame,
    IReadOnlyList<CilInstruction> Key,
    IReadOnlyList<CilInstruction> FramePointer,
    IMethodDescriptor Peek,
    IMethodDescriptor Poke);
