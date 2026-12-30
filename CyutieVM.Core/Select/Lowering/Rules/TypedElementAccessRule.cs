using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class TypedElementAccessRule : ILoweringRule
{
    public string Name => "typed-element-access";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Ldelem_I1, CilCode.Ldelem_U1, CilCode.Ldelem_I2, CilCode.Ldelem_U2,
        CilCode.Ldelem_U4, CilCode.Ldelem_I8, CilCode.Ldelem_I, CilCode.Ldelem_R8, CilCode.Stelem_R8,
        CilCode.Stelem_I1, CilCode.Stelem_I2, CilCode.Stelem_I8, CilCode.Stelem_I,
        CilCode.Ldelema, CilCode.Ldelem, CilCode.Stelem,
        CilCode.Ldelem_R4, CilCode.Stelem_R4
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        if (core.IsHostArray(operands[0])) return HostArrayAccess.Lower(context, instruction, operands);

        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldelem_I1:
                return (core.EmitLdElem(operands[0], operands[1], 8), Width.Int32);
            case CilCode.Ldelem_U1:
                return (core.EmitLdElem(operands[0], operands[1], 8, false), Width.Int32);
            case CilCode.Ldelem_I2:
                return (core.EmitLdElem(operands[0], operands[1], 16), Width.Int32);
            case CilCode.Ldelem_U2:
                return (core.EmitLdElem(operands[0], operands[1], 16, false), Width.Int32);
            // A 32-bit value is held sign-extended even when unsigned.
            case CilCode.Ldelem_U4:
                return (core.EmitLdElem(operands[0], operands[1], 32), Width.Int32);

            case CilCode.Ldelem_I8:
            case CilCode.Ldelem_I:
                return (core.EmitLdElem(operands[0], operands[1]), Width.Int64);

            // Typed as floating point to make integer operations on the result be refused.
            case CilCode.Ldelem_R8:
                return (core.EmitLdElem(operands[0], operands[1]), Width.Double);

            case CilCode.Ldelem_R4:
                return (core.EmitLdElem(operands[0], operands[1]), Width.Single);

            case CilCode.Stelem_I1:
                core.EmitStElem(operands[0], operands[1], operands[2], 8);
                return null;
            case CilCode.Stelem_I2:
                core.EmitStElem(operands[0], operands[1], operands[2], 16);
                return null;
            case CilCode.Stelem_I8:
            case CilCode.Stelem_I:
            case CilCode.Stelem_R8:
                core.EmitStElem(operands[0], operands[1], operands[2]);
                return null;

            // A single is smaller than a cell. The value is rounded to single before it is stored.
            case CilCode.Stelem_R4:
                core.EmitStElem(operands[0], operands[1], core.EmitFloatOp(FloatOp.ToSingle, operands[2]));
                return null;

            case CilCode.Ldelem:
            {
                if (!TokenAccessWidth.TryLoad(instruction, context, out var loadBits, out var loadSigned))
                    throw context.Unsupported(instruction,
                        "ldelem of this element type is not provably one cell wide.");
                return loadBits == 0
                    ? (core.EmitLdElem(operands[0], operands[1]), Width.Int64)
                    : (core.EmitLdElem(operands[0], operands[1], loadBits, loadSigned), Width.Int32);
            }

            case CilCode.Stelem:
            {
                if (!TokenAccessWidth.TryStore(instruction, context, out var storeBits))
                    throw context.Unsupported(instruction,
                        "stelem of this element type is not provably one cell wide.");
                var stored = core.RoundedFor(instruction.Operand as ITypeDefOrRef, operands[2]);
                if (storeBits == 0) core.EmitStElem(operands[0], operands[1], stored);
                else core.EmitStElem(operands[0], operands[1], stored, storeBits);
                return null;
            }

            case CilCode.Ldelema:
            {
                var addressCells = context.ArrayElementCells(instruction);
                if (addressCells <= 0)
                    throw context.Unsupported(instruction,
                        "ldelema of this element type is not provably any fixed number of cells wide.");
                return (core.EmitLdElemA(operands[0], operands[1], addressCells), Width.Int64);
            }

            default:
                throw context.Unsupported(instruction,
                    $"{nameof(TypedElementAccessRule)} was given {instruction.OpCode.Code} but does not claim it.");
        }
    }
}
