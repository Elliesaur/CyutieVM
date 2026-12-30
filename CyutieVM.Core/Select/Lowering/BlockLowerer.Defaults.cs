using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Select.Lowering.Rules;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// A slot the host stores is one cell and one null handle write is enough. A module struct spans cells and is scalarized
// or refused.
internal sealed partial class BlockLowerer
{
    private TypeSignature? WrittenInPlace(Expression<CilInstruction> address)
    {
        return address is InstructionExpression<CilInstruction> { Instruction.Operand: IFieldDescriptor field }
               && WrittenFrameworkValues.IsWritten(_core.Module, field)
            ? field.Signature?.FieldType
            : null;
    }

    private bool TryLowerInitObject(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.OpCode.Code == CilCode.Initobj)
        {
            // Nullable is the one framework value type this compiler lays out. Zeroing both cells lets
            // GetValueOrDefault read the value cell without a test.
            if (ins.Operand is TypeSpecification { Signature: { } initNullable }
                && NullableShape.WrappedTypeOf(initNullable) is not null
                && StructFieldAccess.TryReceiverChain(e.Arguments[0], true, out var initRoot, out var initPath)
                && SlotTypeOf(initRoot) is { } initRootType
                && StructShapeOf(initRootType) is { } initRootShape)
            {
                var initPointer = MemoryBackedPointer(initRoot!);
                foreach (var cell in new[] { NullableShape.HasValueField, NullableShape.ValueField })
                {
                    if (!StructFieldAccess.TryResolveNamedLeaf(initRootShape, initPath!, cell, out _,
                            out var initDotted, out var initOffset))
                        throw Unsupported(ins,
                            $"A nullable's {cell} cell has no place in the receiver's own shape.");

                    if (initPointer is { } pointer)
                        _core.EmitStoreInd(pointer, _core.EmitConst(Value.I64(0)), initOffset);
                    else
                        _structFields[(initRoot!, initDotted)] = _core.EmitConst(Value.I64(0));
                }

                MarkReceiverSeen(e.Arguments[0]);
                result = null;
                return true;
            }

            if (AstInterceptions.TryZeroStruct(_scope, e, ins))
            {
                result = null;
                return true;
            }

            var heldLocal = StructFieldAccess.TryReceiverLocal(e.Arguments[0], true, out var maybeHeld)
                            && maybeHeld is not null
                            && SlotOffset(maybeHeld) is not null
                            && HostValueLocals.IsHostSlotType(maybeHeld.VariableType);

            var heldField = e.Arguments[0] is InstructionExpression<CilInstruction> fieldAddress
                            && fieldAddress.Instruction.OpCode.Code is CilCode.Ldflda or CilCode.Ldsflda
                            && fieldAddress.Instruction.Operand is IFieldDescriptor blanked
                            && blanked.Signature?.FieldType is { } blankedType
                            && HostValueLocals.IsHostSlotType(blankedType);

            // A framework value that nothing changes in place is a handle cell behind any address. That includes the
            // out argument of a specialized routine.
            var handle = ins.Operand is ITypeDefOrRef handled && TokenAccessWidth.IsHandle(handled)
                ? handled.ToTypeSignature(true)
                : null;

            if (!heldLocal && !heldField && handle is null
                && !ReflectionSiteLowering.IsReferenceDefaultTarget(ins.Operand)
                && (ins.Operand is not TypeReference initTypeRef
                    || !ReflectionSiteLowering.IsSingleCellDefaultTarget(initTypeRef)))
                throw Unsupported(ins, "initobj over a non-struct/unresolvable type is not supported.");

            var blank = heldLocal ? maybeHeld!.VariableType : heldField ? WrittenInPlace(e.Arguments[0]) : handle;

            EClassId Nothing()
            {
                return blank is not null && _core.Accepts.BoxFrameworkValueInPlace
                    ? _metadata.LowerDefaultBox(blank)
                    : _core.EmitConst(Value.I64(0));
            }

            if (StructFieldAccess.TryReceiverLocal(e.Arguments[0], true, out var scalarInitLocal))
            {
                var scalarZero = Nothing();
                if (SlotOffset(scalarInitLocal!) is { } scalarInitLocalOffset)
                    _core.EmitStoreInd(_core.FrameAddrNode(scalarInitLocalOffset), scalarZero, 0);
                else
                    _current[new SsaVariable(false, scalarInitLocal!.Index)] = scalarZero;
                result = null;
                return true;
            }

            EClassId? scalarInitPtr = null;
            if (StructFieldAccess.TryReceiverParameter(e.Arguments[0], true, out var scalarInitParam))
                scalarInitPtr = MemoryBackedPointer(scalarInitParam!);
            if (scalarInitPtr is { } scalarParamPtr)
            {
                _core.EmitStoreInd(scalarParamPtr, _core.EmitConst(Value.I64(0)), 0);
                result = null;
                return true;
            }

            var (scalarInitAddr, _) = Eval(e.Arguments[0]);
            var scalarInitAddrMaterialized = _core.Decode(scalarInitAddr);
            _core.EmitStoreInd(scalarInitAddrMaterialized, Nothing(), 0);
            result = null;
            return true;
        }

        result = null;
        return false;
    }
}
