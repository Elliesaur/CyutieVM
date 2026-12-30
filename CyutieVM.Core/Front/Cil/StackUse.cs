using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Cil;

/// <summary>An instruction that takes a value off the stack and how far below the top it takes it.</summary>
internal readonly record struct StackUse(CilInstruction Instruction, int Depth);
