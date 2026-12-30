using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class StackDuplicationRule : ILoweringRule
{
    public string Name => "dup";

    public IReadOnlyCollection<CilCode> Opcodes { get; } = [CilCode.Dup];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        if (instruction.OpCode.Code != CilCode.Dup)
            throw context.Unsupported(instruction,
                $"{nameof(StackDuplicationRule)} was given {instruction.OpCode.Code} but does not claim it.");

        return (operands[0], operandWidths[0]);
    }
}
