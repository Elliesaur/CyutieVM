using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class StoredLiteralRule : ILoweringRule
{
    public string Name => "carried-literal";

    public IReadOnlyCollection<CilCode> Opcodes { get; } = [CilCode.Ldstr, CilCode.Ldnull];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        // The writer supplies the type because a rule has no module to name a corlib type with.
        return (context.Core.EmitStored(instruction, operands, null), Width.Int64);
    }
}
