using AsmResolver.PE.DotNet.Cil;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil.Patterns;

internal sealed class CilInstructionPattern : Pattern<CilInstruction>
{
    private readonly CilCode[] _codes;

    public static CilInstructionPattern Int32Constant { get; } = new(null,
        CilCode.Ldc_I4, CilCode.Ldc_I4_S, CilCode.Ldc_I4_M1, CilCode.Ldc_I4_0, CilCode.Ldc_I4_1, CilCode.Ldc_I4_2,
        CilCode.Ldc_I4_3, CilCode.Ldc_I4_4, CilCode.Ldc_I4_5, CilCode.Ldc_I4_6, CilCode.Ldc_I4_7, CilCode.Ldc_I4_8);
    private readonly Func<object?, bool>? _operand;

    public CilInstructionPattern(Func<object?, bool>? operand, params CilCode[] codes)
    {
        _codes = codes;
        _operand = operand;
    }

    protected override void MatchChildren(CilInstruction input, MatchResult result)
    {
        if (!_codes.Contains(input.OpCode.Code) || (_operand is not null && !_operand(input.Operand)))
            result.IsSuccess = false;
    }
}
