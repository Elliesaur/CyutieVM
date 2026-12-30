using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Binds the synthetic variable Echo gives a <c>dup</c> of a <c>newarr</c> to its allocation.</summary>
internal readonly record struct ArrayLiteralTemp(
    EClassId Array,
    Width Width,
    InstructionExpression<CilInstruction> Newarr);
