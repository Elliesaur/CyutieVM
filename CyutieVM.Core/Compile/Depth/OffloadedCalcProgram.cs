using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Represents the program that the offloaded calcs are compiled into.</summary>
internal sealed record OffloadedCalcProgram(
    byte[] Blob,
    int HeapBase,
    byte[] KeyMaterial,
    IReadOnlyList<int> Addresses,
    DepthInterpreter Interpreter,
    int Level,
    DepthInterpreter? Stacked,
    ContainerAssignment Readings);
