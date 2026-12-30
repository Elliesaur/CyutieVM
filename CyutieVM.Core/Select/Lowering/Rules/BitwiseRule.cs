using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class BitwiseRule : ILoweringRule
{
    public string Name => "bitwise";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
        [CilCode.And, CilCode.Or, CilCode.Xor, CilCode.Not];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        return instruction.OpCode.Code switch
        {
            CilCode.And => (core.EmitBinary(ENodeOp.And, operands[0], operands[1]),
                WidthInference.CombineWidth(operandWidths[0], operandWidths[1])),
            CilCode.Or => (core.EmitBinary(ENodeOp.Or, operands[0], operands[1]),
                WidthInference.CombineWidth(operandWidths[0], operandWidths[1])),
            CilCode.Xor => (core.EmitBinary(ENodeOp.Xor, operands[0], operands[1]),
                WidthInference.CombineWidth(operandWidths[0], operandWidths[1])),

            CilCode.Not => (core.EmitUnary(ENodeOp.Not, operands[0]), operandWidths[0]),

            _ => throw context.Unsupported(instruction,
                $"{nameof(BitwiseRule)} was given {instruction.OpCode.Code} but does not claim it.")
        };
    }
}
