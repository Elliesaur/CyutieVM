using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class FieldAccessRule : ILoweringRule
{
    public string Name => "field-access";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Ldfld, CilCode.Stfld, CilCode.Ldflda,
        CilCode.Ldsfld, CilCode.Stsfld, CilCode.Ldsflda,
        CilCode.Ldind_I4, CilCode.Stind_I4
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var core = context.Core;

        // A null handle would read low frame cells without faulting. Only receivers known to be objects are null
        // checked because a struct at frame address zero is valid.
        var receiver = instruction.OpCode.Code is CilCode.Ldfld or CilCode.Stfld or CilCode.Ldflda
                       && context.HasObjectReceiver(instruction)
            ? core.NullChecked(operands[0])
            : operands.Length > 0
                ? operands[0]
                : default;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldfld:
                return (RecordKindOfLoad(context, instruction,
                        core.EmitLoadField(receiver, context.FieldOffsetOf(instruction))),
                    WidthInference.FieldWidth(instruction));

            case CilCode.Ldflda:
                return (core.EmitLoadFieldAddr(receiver, context.FieldOffsetOf(instruction)), Width.Int64);

            case CilCode.Stfld:
            {
                if (context.IsDeadStore(instruction)) return null;
                var store = core.EmitStoreField(
                    receiver, core.RoundedFor(FieldType(instruction), operands[1]), context.FieldOffsetOf(instruction));
                core.RecordProvenance(store, instruction);
                return null;
            }

            case CilCode.Ldsfld:
                return (RecordKindOfLoad(context, instruction, LoadStatic(context, instruction)),
                    WidthInference.FieldWidth(instruction));

            case CilCode.Ldsflda:
                return (core.EmitLoadStaticAddr(context.StaticOffsetOf(instruction)), Width.Int64);

            case CilCode.Stsfld:
            {
                if (context.TryFoldStatic(instruction, out _)) return null;
                var store = core.EmitStoreStatic(
                    core.RoundedFor(FieldType(instruction), operands[0]), context.StaticOffsetOf(instruction));
                core.RecordProvenance(store, instruction);
                return null;
            }

            case CilCode.Ldind_I4:
                return (core.EmitLoadInd(operands[0], 0), Width.Int32);

            case CilCode.Stind_I4:
            {
                if (context.IsDeadStore(instruction)) return null;
                var store = core.EmitStoreInd(operands[0], operands[1], 0);
                core.RecordProvenance(store, instruction);
                return null;
            }

            default:
                throw context.Unsupported(instruction,
                    $"{nameof(FieldAccessRule)} was given {instruction.OpCode.Code} but does not claim it.");
        }
    }

    private static EClassId RecordKindOfLoad(
        ILoweringContext context, CilInstruction instruction, EClassId loaded)
    {
        if (context.LoadsOnlyHostObjects(instruction))
            context.Core.ReferenceKinds.Record(loaded, ReferenceKind.Handle);

        context.NoteConcreteTypeOfLoad(instruction, loaded);

        return loaded;
    }

    private static TypeSignature? FieldType(CilInstruction instruction)
    {
        return instruction.Operand is IFieldDescriptor { Signature: { } field } ? field.FieldType : null;
    }

    private static EClassId LoadStatic(ILoweringContext context, CilInstruction instruction)
    {
        return context.TryFoldStatic(instruction, out var constant)
            ? context.Core.EmitConst(constant)
            : context.Core.EmitLoadStatic(context.StaticOffsetOf(instruction));
    }
}
