using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class ArithmeticRule : ILoweringRule
{
    public string Name => "arith";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Add, CilCode.Sub, CilCode.Mul, CilCode.Div, CilCode.Rem,
        CilCode.Neg, CilCode.Shl, CilCode.Shr, CilCode.Shr_Un
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        if (FloatArithmetic(instruction.OpCode.Code, operandWidths) is { } floatOp)
        {
            var computed = floatOp is FloatOp.Neg
                ? core.EmitFloatOp(floatOp, operands[0])
                : core.EmitFloatOp(floatOp, operands[0], operands[1]);
            core.RecordProvenance(computed, instruction);

            // The CLR computes an operation on float32 operands alone as float32 and the result is therefore rounded to
            // single.
            return IsSingle(operandWidths)
                ? (core.EmitFloatOp(FloatOp.ToSingle, computed), Width.Single)
                : (computed, Width.Double);
        }

        switch (instruction.OpCode.Code)
        {
            case CilCode.Add:
                return Wrapping(core, ENodeOp.Add, instruction, operands, operandWidths);
            case CilCode.Sub:
                return Wrapping(core, ENodeOp.Sub, instruction, operands, operandWidths);
            case CilCode.Mul:
                return Wrapping(core, ENodeOp.Mul, instruction, operands, operandWidths);
            case CilCode.Shl:
                return Wrapping(core, ENodeOp.Shl, instruction, operands, operandWidths);

            case CilCode.Div:
                return DivRem(core, ENodeOp.Div, operands, operandWidths);
            case CilCode.Rem:
                return DivRem(core, ENodeOp.Rem, operands, operandWidths);

            case CilCode.Shr:
                return (core.EmitShiftRightArithmetic(operands[0], operands[1]),
                    WidthInference.CombineWidth(operandWidths[0], operandWidths[1]));

            case CilCode.Shr_Un:
                return (core.EmitShiftRightUnsigned(operands[0], operandWidths[0], operands[1]),
                    WidthInference.CombineWidth(operandWidths[0], operandWidths[1]));

            case CilCode.Neg:
            {
                var negated = core.EmitUnary(ENodeOp.Sub, operands[0]);
                core.RecordProvenance(negated, instruction);
                return (core.TruncateIfInt32(negated, operandWidths[0]), operandWidths[0]);
            }

            default:
                throw context.Unsupported(instruction,
                    $"{nameof(ArithmeticRule)} was given {instruction.OpCode.Code} but does not claim it.");
        }
    }

    private static FloatOp? FloatArithmetic(CilCode code, ReadOnlySpan<Width> operandWidths)
    {
        var isFloat = false;
        foreach (var width in operandWidths)
            if (width.IsFloatingPoint())
                isFloat = true;
        if (!isFloat) return null;

        return code switch
        {
            CilCode.Add => FloatOp.Add,
            CilCode.Sub => FloatOp.Sub,
            CilCode.Mul => FloatOp.Mul,
            CilCode.Div => FloatOp.Div,
            CilCode.Rem => FloatOp.Rem,
            CilCode.Neg => FloatOp.Neg,
            _ => null
        };
    }

    private static bool IsSingle(ReadOnlySpan<Width> operandWidths)
    {
        foreach (var width in operandWidths)
            if (width != Width.Single)
                return false;

        return true;
    }

    private static (EClassId Id, Width Width) DivRem(LiftCore core, ENodeOp op,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var width = WidthInference.CombineWidth(operandWidths[0], operandWidths[1]);
        var result = core.EmitDivRem(op, operands[0], operands[1],
            width == Width.Int32 ? 32 : 64);
        return (core.PinFaulting(result), width);
    }

    private static (EClassId Id, Width Width) Wrapping(LiftCore core, ENodeOp op, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var result = core.EmitBinary(op, operands[0], operands[1]);
        core.RecordProvenance(result, instruction);
        var width = WidthInference.CombineWidth(operandWidths[0], operandWidths[1]);
        return (core.TruncateIfInt32(result, width), width);
    }
}
