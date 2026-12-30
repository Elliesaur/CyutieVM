using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class ConversionRule : ILoweringRule
{
    public string Name => "conv";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Conv_I1, CilCode.Conv_U1, CilCode.Conv_I2, CilCode.Conv_U2,
        CilCode.Conv_I4, CilCode.Conv_U4, CilCode.Conv_I8, CilCode.Conv_U8,
        CilCode.Conv_I, CilCode.Conv_U,
        CilCode.Conv_R4, CilCode.Conv_R8, CilCode.Conv_R_Un
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Conv_R8:
                return (operandWidths[0].IsFloatingPoint()
                    ? operands[0]
                    : core.EmitFloatOp(FloatOp.FromInt64, operands[0]), Width.Double);

            // A 32-bit value is held sign-extended.
            case CilCode.Conv_R_Un:
                return (core.EmitFloatOp(FloatOp.FromUInt64, operandWidths[0] == Width.Int32
                    ? core.EmitTruncate(operands[0], 32, false)
                    : operands[0]), Width.Double);

            case CilCode.Conv_R4:
            {
                var asDouble = operandWidths[0].IsFloatingPoint()
                    ? operands[0]
                    : core.EmitFloatOp(FloatOp.FromInt64, operands[0]);
                return (core.EmitFloatOp(FloatOp.ToSingle, asDouble), Width.Single);
            }
        }

        // A float source truncates toward zero first. The integer table then narrows the result.
        if (operandWidths[0].IsFloatingPoint())
        {
            var truncated = core.EmitFloatOp(FloatOp.ToInt64, operands[0]);
            var fromFloat = WidthInference.ConvOf(instruction.OpCode.Code, Width.Int64)
                            ?? throw context.Unsupported(instruction,
                                $"conv opcode {instruction.OpCode.Code} is outside the virtualizable subset.");
            return (fromFloat.WidthBits is { } floatBits
                ? core.EmitTruncate(truncated, floatBits, fromFloat.Signed)
                : truncated, fromFloat.ResultWidth);
        }

        var spec = WidthInference.ConvOf(instruction.OpCode.Code, operandWidths[0])
                   ?? throw context.Unsupported(instruction,
                       $"conv opcode {instruction.OpCode.Code} is outside the virtualizable subset.");

        var result = spec.WidthBits is { } bits
            ? core.EmitTruncate(operands[0], bits, spec.Signed)
            : operands[0];

        return (result, spec.ResultWidth);
    }
}
