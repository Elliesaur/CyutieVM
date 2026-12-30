using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class LocalAccessRule : ILoweringRule
{
    public string Name => "local-access";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Ldloc, CilCode.Ldloc_0, CilCode.Ldloc_1, CilCode.Ldloc_2, CilCode.Ldloc_3, CilCode.Ldloc_S,
        CilCode.Stloc, CilCode.Stloc_0, CilCode.Stloc_1, CilCode.Stloc_2, CilCode.Stloc_3, CilCode.Stloc_S,
        CilCode.Ldarg, CilCode.Ldarg_0, CilCode.Ldarg_1, CilCode.Ldarg_2, CilCode.Ldarg_3, CilCode.Ldarg_S,
        CilCode.Starg, CilCode.Starg_S
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        return instruction.IsStloc() || instruction.IsStarg()
            ? context.BindValue(instruction, operands[0])
            : (context.ReadValue(instruction), context.WidthOf(instruction));
    }
}
