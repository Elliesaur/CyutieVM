using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Lowers the checked arithmetic opcodes and the whole <c>conv.ovf.*</c> family.</summary>
internal sealed class CheckedArithmeticRule : ILoweringRule
{
    public string Name => "checked-arith";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Add_Ovf, CilCode.Sub_Ovf, CilCode.Mul_Ovf,
        CilCode.Add_Ovf_Un, CilCode.Sub_Ovf_Un, CilCode.Mul_Ovf_Un,
        CilCode.Conv_Ovf_I1, CilCode.Conv_Ovf_U1, CilCode.Conv_Ovf_I2, CilCode.Conv_Ovf_U2,
        CilCode.Conv_Ovf_I4, CilCode.Conv_Ovf_U4, CilCode.Conv_Ovf_I8, CilCode.Conv_Ovf_U8,
        CilCode.Conv_Ovf_I, CilCode.Conv_Ovf_U,
        CilCode.Conv_Ovf_I1_Un, CilCode.Conv_Ovf_U1_Un, CilCode.Conv_Ovf_I2_Un, CilCode.Conv_Ovf_U2_Un,
        CilCode.Conv_Ovf_I4_Un, CilCode.Conv_Ovf_U4_Un, CilCode.Conv_Ovf_I8_Un, CilCode.Conv_Ovf_U8_Un,
        CilCode.Conv_Ovf_I_Un, CilCode.Conv_Ovf_U_Un
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        if (CheckedConvSpec.FromCode(instruction.OpCode.Code) is { } spec)
        {
            if (operandWidths[0].IsFloatingPoint())
                return (context.Core.EmitCheckedConvertFromFloat(operands[0], spec), spec.ResultWidth);

            // A 32-bit value is held sign-extended.
            var source = spec.UnsignedSource && operandWidths[0] == Width.Int32
                ? context.Core.EmitTruncate(operands[0], 32, false)
                : operands[0];

            return (context.Core.EmitCheckedConvert(source, spec), spec.ResultWidth);
        }

        var width = WidthInference.CombineWidth(operandWidths[0], operandWidths[1]);
        var widthBits = width == Width.Int32 ? 32 : 64;

        if (UnsignedCheckedOp(instruction.OpCode.Code) is { } unsigned)
        {
            // Lowering it further would raise an exception that the per-method fallback does not catch.
            if (unsigned == ENodeOp.Mul && widthBits == 64)
                throw context.Unsupported(instruction,
                    "A 64-bit unsigned checked multiply needs the high half of the product and this lowering has no "
                    + "node for it. The signed form is lowered in the backend.");

            return (context.Core.EmitCheckedUnsigned(unsigned, operands[0], operands[1], widthBits), width);
        }

        var op = instruction.OpCode.Code switch
        {
            CilCode.Add_Ovf => ENodeOp.AddOvf,
            CilCode.Sub_Ovf => ENodeOp.SubOvf,
            CilCode.Mul_Ovf => ENodeOp.MulOvf,
            _ => throw context.Unsupported(instruction,
                $"{nameof(CheckedArithmeticRule)} was given {instruction.OpCode.Code} but does not claim it.")
        };

        return (context.Core.EmitChecked(op, operands[0], operands[1], widthBits), width);
    }

    private static ENodeOp? UnsignedCheckedOp(CilCode code)
    {
        return code switch
        {
            CilCode.Add_Ovf_Un => ENodeOp.Add,
            CilCode.Sub_Ovf_Un => ENodeOp.Sub,
            CilCode.Mul_Ovf_Un => ENodeOp.Mul,
            _ => null
        };
    }
}
