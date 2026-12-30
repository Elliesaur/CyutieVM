using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class ArrayAccessRule : ILoweringRule
{
    public string Name => "array-access";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Newarr, CilCode.Ldlen, CilCode.Ldelem_I4, CilCode.Ldelem_Ref,
        CilCode.Stelem_I4, CilCode.Stelem_Ref
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        if (instruction.OpCode.Code is not (CilCode.Newarr or CilCode.Ldlen) && core.IsHostArray(operands[0]))
            return HostArrayAccess.Lower(context, instruction, operands);

        switch (instruction.OpCode.Code)
        {
            case CilCode.Newarr:
            {
                // The element width in cells. Zero means the width is unknown.
                var cells = context.ArrayElementCells(instruction);
                if (cells <= 0)
                    throw context.Unsupported(instruction,
                        "newarr of this element type is not provably any fixed number of cells wide.");
                return (
                    core.EmitNewArr(
                        operands[0], cells, LiftCore.ArrayLayoutOf(instruction.Operand as ITypeDefOrRef, cells),
                        core.IsPacked(instruction.Operand as ITypeDefOrRef)),
                    Width.Int64);
            }

            case CilCode.Ldlen:
                return (core.EmitLdLen(operands[0]), Width.Int64);

            case CilCode.Ldelem_I4:
                return (core.EmitLdElem(operands[0], operands[1]), Width.Int32);

            case CilCode.Ldelem_Ref:
                return (core.EmitLdElem(operands[0], operands[1]), Width.Int64);

            case CilCode.Stelem_I4:
            case CilCode.Stelem_Ref:
                core.EmitStElem(operands[0], operands[1], operands[2]);
                return null;

            default:
                throw context.Unsupported(instruction,
                    $"{nameof(ArrayAccessRule)} was given {instruction.OpCode.Code} but does not claim it.");
        }
    }
}
