using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class UnsignedArithmeticRule : ILoweringRule
{
    public string Name => "unsigned-arith";

    public IReadOnlyCollection<CilCode> Opcodes { get; } = [CilCode.Div_Un, CilCode.Rem_Un];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var op = instruction.OpCode.Code switch
        {
            CilCode.Div_Un => ENodeOp.DivUn,
            CilCode.Rem_Un => ENodeOp.RemUn,
            _ => throw context.Unsupported(instruction,
                $"{nameof(UnsignedArithmeticRule)} was given {instruction.OpCode.Code} but does not claim it.")
        };

        var width = WidthInference.CombineWidth(operandWidths[0], operandWidths[1]);
        return (context.Core.EmitDivideUnsigned(op, operands[0], operands[1], width), width);
    }
}
