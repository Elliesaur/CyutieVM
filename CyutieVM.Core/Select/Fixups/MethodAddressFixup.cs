namespace CyutieVM.Core.Select.Fixups;

/// <summary>
///     The placeholder ADD at <see cref="InstructionIndex" /> that linking patches to the base address of
///     <see cref="MethodIndex" /> for a <see cref="EGraph.ENodeOp.MethodAddr" /> site.
/// </summary>
internal readonly record struct MethodAddressFixup(int InstructionIndex, int MethodIndex);
