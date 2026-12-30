using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using Echo.Ast;

namespace CyutieVM.Core.Front.Cil.Extensions;

internal static class BlockExtensions
{
    /// <summary>Enumerates every CIL instruction of the block in true execution order.</summary>
    public static IEnumerable<CilInstruction> OrderedInstructions(this Block block)
    {
        return block.Segments.SelectMany(segment => segment
            .SelectMany(statement => statement.GetAllNodes())
            .OfType<InstructionExpression<CilInstruction>>()
            .Select(expression => expression.Instruction)
            .OrderBy(instruction => instruction.Offset));
    }
}
