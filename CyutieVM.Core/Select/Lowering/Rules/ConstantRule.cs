using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class ConstantRule : ILoweringRule
{
    public string Name => "const";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Ldc_I4_M1, CilCode.Ldc_I4_0, CilCode.Ldc_I4_1, CilCode.Ldc_I4_2, CilCode.Ldc_I4_3,
        CilCode.Ldc_I4_4, CilCode.Ldc_I4_5, CilCode.Ldc_I4_6, CilCode.Ldc_I4_7, CilCode.Ldc_I4_8,
        CilCode.Ldc_I4_S, CilCode.Ldc_I4, CilCode.Ldc_I8, CilCode.Ldc_R4, CilCode.Ldc_R8, CilCode.Ldstr,
        CilCode.Ldnull
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        return instruction.OpCode.Code switch
        {
            CilCode.Ldc_I8 => (core.EmitConst(Value.I64((long)instruction.Operand!)), Width.Int64),
            CilCode.Ldc_R8 => (core.EmitConst(Value.F64((double)instruction.Operand!)), Width.Double),

            CilCode.Ldc_R4 => (core.EmitConst(Value.F64((float)instruction.Operand!)), Width.Single),

            CilCode.Ldstr => (core.EmitLoadString((string)instruction.Operand!), Width.Int64),

            CilCode.Ldnull => (core.EmitConst(Value.Ref(core.Boundary.NullHandle)), Width.Int64),

            _ => (core.EmitConst(Value.I64(Convert.ToInt64(instruction.GetLdcI4Constant()))), Width.Int32)
        };
    }
}
