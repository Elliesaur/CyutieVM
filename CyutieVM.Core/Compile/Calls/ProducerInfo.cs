using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using Echo.DataFlow;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents an instruction that made a value and the type it declares for it.</summary>
internal readonly record struct ProducerInfo(DataFlowNode<CilInstruction> Node, TypeSignature? Type);
