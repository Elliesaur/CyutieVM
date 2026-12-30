using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using Echo.Ast;

namespace CyutieVM.Core.Front.ControlFlow;

/// <summary>Reads a block's own instructions in the order they run.</summary>
internal static class BlockInstructions
{
    public static IEnumerable<CilInstruction> Of(Block block)
    {
        return block.Statements
            .SelectMany(statement => statement.GetAllNodes())
            .OfType<InstructionExpression<CilInstruction>>()
            .Select(expression => expression.Instruction);
    }
}
