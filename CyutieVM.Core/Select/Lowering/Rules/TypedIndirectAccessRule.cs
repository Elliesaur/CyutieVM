using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class TypedIndirectAccessRule : ILoweringRule
{
    public string Name => "typed-indirect-access";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Ldind_I1, CilCode.Ldind_U1, CilCode.Ldind_I2, CilCode.Ldind_U2,
        CilCode.Ldind_U4, CilCode.Ldind_I8, CilCode.Ldind_I, CilCode.Ldind_Ref,
        CilCode.Stind_I1, CilCode.Stind_I2, CilCode.Stind_I8, CilCode.Stind_I, CilCode.Stind_Ref,
        CilCode.Ldind_R8, CilCode.Stind_R8,
        CilCode.Ldind_R4, CilCode.Stind_R4,
        CilCode.Ldobj, CilCode.Stobj, CilCode.Cpobj
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldind_I1:
                return (Narrowed(core, core.EmitLoadInd(operands[0], 0), 8, true), Width.Int32);
            case CilCode.Ldind_U1:
                return (Narrowed(core, core.EmitLoadInd(operands[0], 0), 8, false), Width.Int32);
            case CilCode.Ldind_I2:
                return (Narrowed(core, core.EmitLoadInd(operands[0], 0), 16, true), Width.Int32);
            case CilCode.Ldind_U2:
                return (Narrowed(core, core.EmitLoadInd(operands[0], 0), 16, false), Width.Int32);
            // A 32-bit value is held sign-extended even when unsigned.
            case CilCode.Ldind_U4:
                return (Narrowed(core, core.EmitLoadInd(operands[0], 0), 32, true), Width.Int32);

            case CilCode.Ldind_I8:
            case CilCode.Ldind_I:
            case CilCode.Ldind_Ref:
                return (core.EmitLoadInd(operands[0], 0), Width.Int64);

            // Typed as floating point to make integer operations on the result be refused.
            case CilCode.Ldind_R8:
                return (core.EmitLoadInd(operands[0], 0), Width.Double);

            case CilCode.Ldind_R4:
                return (core.EmitLoadInd(operands[0], 0), Width.Single);

            case CilCode.Stind_I1:
                return Store(context, instruction, operands, 8, true);
            case CilCode.Stind_I2:
                return Store(context, instruction, operands, 16, true);
            case CilCode.Stind_I8:
            case CilCode.Stind_I:
            case CilCode.Stind_Ref:
            case CilCode.Stind_R8:
                return Store(context, instruction, operands, null, true);

            // A single is smaller than a cell. The value is rounded to single before it is stored.
            case CilCode.Stind_R4:
                return StoreRounded(context, instruction, operands);

            case CilCode.Ldobj:
            {
                if (!TokenAccessWidth.TryLoad(instruction, context, out var loadBits, out var loadSigned))
                    throw context.Unsupported(instruction,
                        "ldobj of this type is not provably one cell wide.");
                var loaded = core.EmitLoadInd(operands[0], 0);
                return loadBits == 0
                    ? (loaded, Width.Int64)
                    : (Narrowed(core, loaded, loadBits, loadSigned), Width.Int32);
            }

            case CilCode.Stobj:
            {
                if (!TokenAccessWidth.TryStore(instruction, context, out var storeBits))
                    throw context.Unsupported(instruction,
                        "stobj of this type is not provably one cell wide.");
                return Store(context, instruction, operands, storeBits == 0 ? null : storeBits, true);
            }

            case CilCode.Cpobj:
            {
                if (!TokenAccessWidth.TryStore(instruction, context, out _))
                    throw context.Unsupported(instruction,
                        "cpobj of this type is not provably one cell wide.");
                var copied = core.EmitStoreInd(operands[0], core.EmitLoadInd(operands[1], 0), 0);
                core.RecordProvenance(copied, instruction);
                return null;
            }

            default:
                throw context.Unsupported(instruction,
                    $"{nameof(TypedIndirectAccessRule)} was given {instruction.OpCode.Code} but does not claim it.");
        }
    }

    private static (EClassId Id, Width Width)? StoreRounded(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands)
    {
        if (context.IsDeadStore(instruction)) return null;

        var core = context.Core;
        var store = core.EmitStoreInd(operands[0], core.EmitFloatOp(FloatOp.ToSingle, operands[1]), 0);
        core.RecordProvenance(store, instruction);
        return null;
    }

    private static EClassId Narrowed(LiftCore core, EClassId loaded, int widthBits, bool signed)
    {
        return core.EmitTruncate(loaded, widthBits, signed);
    }

    private static (EClassId Id, Width Width)? Store(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, int? widthBits, bool signed)
    {
        if (context.IsDeadStore(instruction)) return null;

        var core = context.Core;
        var value = widthBits is { } bits
            ? core.EmitTruncate(operands[1], bits, signed)
            : core.RoundedFor(instruction.Operand as ITypeDefOrRef, operands[1]);
        var store = core.EmitStoreInd(operands[0], value, 0);
        core.RecordProvenance(store, instruction);
        return null;
    }
}
