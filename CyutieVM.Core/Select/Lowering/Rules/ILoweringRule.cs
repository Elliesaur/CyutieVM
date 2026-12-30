using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Lowers one family of CIL opcodes into the value graph.</summary>
internal interface ILoweringRule
{
    string Name { get; }

    IReadOnlyCollection<CilCode> Opcodes { get; }

    (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths);
}
