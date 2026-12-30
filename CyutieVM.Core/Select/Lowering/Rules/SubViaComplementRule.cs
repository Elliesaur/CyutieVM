using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Lowers <c>sub</c> as <c>a + (~b + 1)</c>.</summary>
internal sealed class SubViaComplementRule : ILoweringRule
{
    private readonly ArithmeticRule _arithmetic = new();

    public string Name => "sub-via-complement";

    public IReadOnlyCollection<CilCode> Opcodes { get; } = [CilCode.Sub];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        foreach (var operand in operandWidths)
            if (operand.IsFloatingPoint())
                return _arithmetic.Lower(context, instruction, operands, operandWidths);

        var core = context.Core;

        var complement = core.EmitUnary(ENodeOp.Not, operands[1]);
        var negated = core.EmitBinary(ENodeOp.Add, complement, core.EmitConst(Value.I64(1)));
        var result = core.EmitBinary(ENodeOp.Add, operands[0], negated);
        core.RecordProvenance(result, instruction);

        var width = WidthInference.CombineWidth(operandWidths[0], operandWidths[1]);
        return (core.TruncateIfInt32(result, width), width);
    }
}
