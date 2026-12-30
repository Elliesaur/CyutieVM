using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private bool TryLowerScalarizedStructAccess(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (TryLowerNullableMember(e, ins, out result))
            return true;

        if (TryLowerNullableNew(e, ins, out result))
            return true;

        RefuseOtherNullableMembers(ins);

        result = null;
        if (AstInterceptions.TryStoreLocalField(_scope, e, ins))
            return true;

        if (AstInterceptions.TryLoadLocalField(_scope, e, ins, out result))
            return true;

        if (AstInterceptions.TryStoreParameterField(_scope, e, ins))
            return true;

        if (AstInterceptions.TryLoadParameterField(_scope, e, ins, out result))
            return true;

        if (AstInterceptions.TryStoreAliasedField(_scope, e, ins))
            return true;

        if (AstInterceptions.TryLoadAliasedField(_scope, e, ins, out result))
            return true;

        if (AstInterceptions.TryCopyStruct(_scope, e, ins))
            return true;

        if (TryLowerUnboxedStructStore(e, ins, out result))
            return true;

        if (TryLowerInitObject(e, ins, out result))
            return true;

        if (TryLowerStructByAddress(e, ins, out result))
            return true;

        if (TryLowerStructIntoStatic(e, ins))
            return true;

        if (TryLowerStackStructFieldLoad(e, ins, out result))
            return true;

        if (TryLowerOneCellStructField(e, ins, out result))
            return true;

        if (TryLowerStructIntoByRefField(e, ins, out result))
            return true;

        result = null;
        return false;
    }

    private bool TryLowerStructIntoByRefField(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Stfld || e.Arguments.Count != 2) return false;
        if (!StructFieldAccess.TryReceiverParameter(e.Arguments[0], false, out var receiver)) return false;
        if (StructFieldAccess.ByRefStructTypeOf(receiver!.ParameterType) is not { } receiverType) return false;
        if (StructFieldAccess.AnyFieldOf(StructShapeOfType(receiverType), ins) is not { Nested: not null } field)
            return false;
        if (ins.Operand is not IFieldDescriptor { Signature: { } signature }) return false;
        if (StructFieldAccess.StructTypeOf(signature.FieldType) is not { } fieldStruct) return false;

        MarkReceiverSeen(e.Arguments[0]);
        var leaves = StructLeaves(e.Arguments[1], fieldStruct, ins);
        var pointer = MemoryBackedPointer(receiver)
                      ?? throw Unsupported(ins, "A byref struct parameter has no pointer to store through.");

        var at = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(field.Nested!))
            _core.EmitStoreInd(pointer, leaves[at++], field.Offset + leaf.Offset);

        return true;
    }

    private bool TryLowerStackStructFieldLoad(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Ldfld || e.Arguments.Count != 1) return false;
        if (e.Arguments[0] is not VariableExpression<CilInstruction> stacked) return false;
        if (!TryStackStruct(stacked.Variable, out var held)) return false;

        var shape = StructShapeOfType(held.Type);
        if (StructFieldAccess.FieldOf(shape, ins) is not { } field) return false;

        var at = StructFieldAccess.LeafFieldIndex(shape, StructFieldAccess.CellKeyOf(shape, field));
        result = (held.Leaves[at], field.Width);

        return true;
    }

    private bool TryLowerOneCellStructField(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Ldfld || e.Arguments.Count != 1) return false;
        if (MetadataFacts.HasObjectReceiver(ins)) return false;
        if (ins.Operand is not IFieldDescriptor { Signature.FieldType: var held }) return false;
        if (StructFieldAccess.StructTypeOf(held) is not { } structType) return false;

        var shape = StructShapeOfType(structType);
        if (shape.Size != 1) return false;

        result = (StructLeaves(e, structType, ins)[0], StructFieldAccess.LeafFields(shape).First().Width);

        return true;
    }

    private bool TryLowerStructByAddress(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Stobj || e.Arguments.Count != 2) return false;
        if (ins.Operand is not TypeDefinition { IsValueType: true } stored) return false;

        var shape = StructShapeOfType(stored);
        if (shape.Size <= 1) return false;

        var (address, _) = Eval(e.Arguments[0]);
        var pointer = _core.Decode(address);
        var leaves = StructLeaves(e.Arguments[1], stored, ins);

        var at = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
            _core.EmitStoreInd(pointer, leaves[at++], leaf.Offset);

        return true;
    }

    private bool TryLowerStructIntoStatic(InstructionExpression<CilInstruction> e, CilInstruction ins)
    {
        if (ins.OpCode.Code != CilCode.Stsfld || e.Arguments.Count != 1) return false;
        if (ins.Operand is not IFieldDescriptor { Signature.FieldType: var held }) return false;
        if (StructFieldAccess.StructTypeOf(held) is not { } stored) return false;

        var shape = StructShapeOfType(stored);
        if (shape.Size <= 1) return false;

        var leaves = StructLeaves(e.Arguments[0], stored, ins);
        var address = _core.EmitLoadStaticAddr(StaticOffset(ins));

        var at = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
            _core.EmitStoreInd(address, leaves[at++], leaf.Offset);

        return true;
    }

    private bool TryLowerNullableMember(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) return false;
        if (ins.Operand is not IMethodDescriptor callee) return false;
        if (NullableCellOf(callee.Name?.ToString()) is not { } cell) return false;
        if (callee.DeclaringType is not TypeSpecification { Signature: { } declaring }) return false;
        if (NullableShape.WrappedTypeOf(declaring) is null) return false;
        if (e.Arguments.Count != 1) return false;

        if (!StructFieldAccess.TryReceiverChain(e.Arguments[0], true, out var root, out var path))
            return false;
        if (SlotTypeOf(root) is not { } rootType) return false;
        if (StructShapeOf(rootType) is not { } rootShape) return false;
        if (!StructFieldAccess.TryResolveNamedLeaf(rootShape, path!, cell, out var leaf,
                out var dotted, out var offset))
            return false;

        MarkReceiverSeen(e.Arguments[0]);
        if (MemoryBackedPointer(root!) is { } pointer)
        {
            result = (_core.EmitLoadInd(pointer, offset), leaf!.Width);
            return true;
        }

        result = (_structFields.TryGetValue((root!, dotted), out var scalarized)
            ? scalarized
            : throw Unsupported(ins,
                $"Nullable cell {dotted} has no definition in this block and this per block model has no single value "
                + "for it."), leaf!.Width);
        return true;
    }

    private bool TryLowerNullableNew(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code is not CilCode.Call) return false;
        if (ins.Operand is not IMethodDescriptor constructor) return false;
        if (constructor.Name != ".ctor") return false;
        if (constructor.DeclaringType is not TypeSpecification { Signature: { } declaring }) return false;
        if (NullableShape.WrappedTypeOf(declaring) is null) return false;
        if (e.Arguments.Count != 2)
            throw Unsupported(ins, "A nullable's constructor takes exactly one value.");

        if (!StructFieldAccess.TryReceiverChain(e.Arguments[0], true, out var root, out var path))
            throw Unsupported(ins, "A nullable constructed anywhere but into a slot is not supported.");
        if (SlotTypeOf(root) is not { } rootType || StructShapeOf(rootType) is not { } shape)
            throw Unsupported(ins, "A nullable constructed into a slot with no shape is not supported.");

        var (value, _) = Eval(e.Arguments[1]);
        var cells = new (string Name, EClassId Id)[]
        {
            (NullableShape.HasValueField, _core.EmitConst(Value.I64(1))),
            (NullableShape.ValueField, _core.Decode(value))
        };

        var pointer = MemoryBackedPointer(root!);
        foreach (var (name, id) in cells)
        {
            if (!StructFieldAccess.TryResolveNamedLeaf(shape, path!, name, out _, out var dotted, out var offset))
                throw Unsupported(ins, $"A nullable's {name} cell has no place in the receiver's own shape.");

            if (pointer is { } ptr)
                _core.EmitStoreInd(ptr, id, offset);
            else
                _structFields[(root!, dotted)] = id;
        }

        MarkReceiverSeen(e.Arguments[0]);
        return true;
    }

    private void RefuseOtherNullableMembers(CilInstruction ins)
    {
        if (ins.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) return;
        if (ins.Operand is not IMethodDescriptor callee) return;
        if (callee.DeclaringType is not TypeSpecification { Signature: { } declaring }) return;
        if (NullableShape.WrappedTypeOf(declaring) is null) return;

        throw Unsupported(ins,
            $"{declaring.FullName}::{callee.Name} is refused because it reads a layout this compiler chose.");
    }

    private static string? NullableCellOf(string? member)
    {
        return member switch
        {
            "get_HasValue" => NullableShape.HasValueField,
            "GetValueOrDefault" => NullableShape.ValueField,
            _ => null
        };
    }

    private static TypeSignature? SlotTypeOf(object? root)
    {
        return root switch
        {
            CilLocalVariable local => local.VariableType,
            Parameter parameter => parameter.ParameterType,
            _ => null
        };
    }

    private bool TryLowerUnboxedStructStore(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.IsStloc()
            && ins.Operand is CilLocalVariable unboxDest
            && e.Arguments[0] is InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Unbox_Any
            } unboxSource
            && unboxSource.Instruction.Operand is TypeDefinition { IsValueType: true } unboxStoreType
            && StructFieldAccess.StructTypeOf(unboxDest.VariableType) == unboxStoreType
            && StructShapeOfType(unboxStoreType) is { Size: > 1 } unboxStoreShape)
        {
            var (boxedValue, _) = Eval(unboxSource.Arguments[0]);
            var leaves = StructFieldAccess.LeafFields(unboxStoreShape).ToList();
            var unboxed = _core.EmitUnbox(StructFieldAccess.BoxTypeId(unboxStoreType),
                _core.Decode(boxedValue), leaves.Count);

            var unboxDestPtr = MemoryBackedPointer(unboxDest);
            for (var leaf = 0; leaf < leaves.Count; leaf++)
                if (unboxDestPtr is { } ptr)
                    _core.EmitStoreInd(ptr, unboxed[leaf], leaves[leaf].Offset);
                else
                    _structFields[(unboxDest, leaves[leaf].Path)] = unboxed[leaf];

            result = null;
            return true;
        }

        result = null;
        return false;
    }

    private bool TryLowerStructComposition(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (TryLowerStructConstructorCall(e, ins, out result))
            return true;

        if (TryLowerNewObjField(e, ins, out result))
            return true;

        if (TryLowerNewObjectIntoLocal(e, ins, out result))
            return true;

        if (TryLowerStructArrayStore(e, ins, out result))
            return true;

        if (TryLowerWideStructIntoField(e, ins, out result))
            return true;

        if (TryLowerNestedStructStore(e, ins, out result))
            return true;

        if (TryLowerStructBoxing(e, ins, out result))
            return true;

        if (AstInterceptions.TryLoadUnboxedField(_scope, e, ins, out result))
            return true;

        if (TryLowerStructCallField(e, ins, out result))
            return true;

        if (TryLowerStructCallStore(e, ins, out result))
            return true;

        // This general copy comes after every narrower shape so that each of those keeps its own lowering.
        if (TryLowerWholeStructIntoLocal(e, ins, out result))
            return true;

        if (TryLowerStructReturn(e, ins, out result))
            return true;

        if (TryLowerDiscardedStructCall(e, ins, out result))
            return true;

        RejectStructReturnCall(ins);

        result = null;
        return false;
    }

    private bool TryLowerDiscardedStructCall(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Pop || e.Arguments.Count != 1) return false;
        if (e.Arguments[0] is not InstructionExpression<CilInstruction> returning
            || !IsStructReturnSite(returning.Instruction)
            || returning.Instruction.Operand is not IMethodDescriptor operand
            || ResolveCallee(operand) is not { Signature: { } signature }
            || !StructFieldAccess.StructReturnNeedsBuffer(signature.ReturnType)
            || StructFieldAccess.StructTypeOf(signature.ReturnType) is not { } returned)
            return false;

        StructLeaves(e.Arguments[0], returned, ins);

        return true;
    }

    // A virtual slot only counts when every override takes the buffer last. Slots that a struct implements are refused
    // because the struct arrives boxed.
    private bool IsStructReturnSite(CilInstruction ins)
    {
        return IsPlainCallSite(ins)
               || (ins is { OpCode.Code: CilCode.Callvirt, Operand: IMethodDescriptor callee }
                   && _conventions?.VirtualCallFor(ResolveCallee(callee)) is not null
                   && !ImplementedByStruct(callee));
    }

    private static bool ImplementedByStruct(IMethodDescriptor callee)
    {
        return callee.DeclaringType is ITypeDefOrRef owner
               && owner.ResolveDefinition() is { IsInterface: true } contract
               && TypeHierarchy.Implementers(contract).Any(type => type.IsValueType);
    }

    private bool IsPlainCallSite(CilInstruction ins)
    {
        return ins.OpCode.Code switch
        {
            CilCode.Call => true,
            CilCode.Callvirt => ins.Operand is IMethodDescriptor callee
                                && IsPlainCall(ResolveCallee(callee)),
            _ => false
        };
    }

    private bool TryLowerWholeStructIntoLocal(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (!ins.IsStloc()) return false;
        if (ins.Operand is not CilLocalVariable destination) return false;
        if (StructFieldAccess.StructTypeOf(destination.VariableType) is not { } destinationType) return false;
        if (e.Arguments.Count != 1) return false;

        var shape = StructShapeOfType(destinationType);
        if (shape.Size <= 1) return false;

        var leaves = StructLeaves(e.Arguments[0], destinationType, ins);
        var destinationPointer = MemoryBackedPointer(destination);

        var leafIndex = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
        {
            var value = leaves[leafIndex++];
            if (destinationPointer is { } pointer) _core.EmitStoreInd(pointer, value, leaf.Offset);
            else _structFields[(destination, leaf.Path)] = value;
        }

        return true;
    }

    private bool TryLowerStructArrayStore(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Stelem || e.Arguments.Count != 3) return false;
        if (ins.Operand is not TypeDefinition { IsValueType: true } elementStruct) return false;

        var shape = StructShapeOfType(elementStruct);
        if (shape.Size <= 1) return false;

        var leaves = StructLeaves(e.Arguments[2], elementStruct, ins);
        var array = _core.Decode(Eval(e.Arguments[0]).Id);
        var index = _core.Decode(Eval(e.Arguments[1]).Id);
        var elementAddress = _core.EmitLdElemA(array, index, shape.Size);

        var leafIndex = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
            _core.EmitStoreInd(elementAddress, leaves[leafIndex++], leaf.Offset);

        return true;
    }

    private bool TryLowerWideStructIntoField(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Stfld || e.Arguments.Count != 2) return false;
        if (!MetadataFacts.HasObjectReceiver(ins)) return false;
        if (ins.Operand is not IFieldDescriptor { Signature: { } signature }) return false;
        if (StructFieldAccess.StructTypeOf(signature.FieldType) is not { } fieldStruct) return false;

        var shape = StructShapeOfType(fieldStruct);
        if (shape.Size <= 1) return false;

        var leaves = StructLeaves(e.Arguments[1], fieldStruct, ins);
        var receiver = _core.Decode(Eval(e.Arguments[0]).Id);
        var offset = FieldOffset(ins);

        var leafIndex = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
            _core.EmitStoreInd(receiver, leaves[leafIndex++], offset + leaf.Offset);

        return true;
    }

    private bool TryLowerNestedStructStore(InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Stfld || e.Arguments.Count != 2) return false;
        if (!StructFieldAccess.TryReceiverChain(e.Arguments[0], true, out var root, out var path)) return false;
        if (root is not CilLocalVariable local) return false;
        if (StructShapeOf(local.VariableType) is not { } rootShape) return false;
        if (!StructFieldAccess.TryResolveNestedField(
                rootShape, path, ins, out var field, out var dotted, out var offset))
            return false;
        if (ins.Operand is not IFieldDescriptor { Signature: { } signature }) return false;
        if (StructFieldAccess.StructTypeOf(signature.FieldType) is not { } fieldStruct) return false;

        var leaves = StructLeaves(e.Arguments[1], fieldStruct, ins);
        var pointer = MemoryBackedPointer(local);

        var leafIndex = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(field!.Nested!))
        {
            var value = leaves[leafIndex++];
            if (pointer is { } cell) _core.EmitStoreInd(cell, value, offset + leaf.Offset);
            else _structFields[(local, $"{dotted}.{leaf.Path}")] = value;
        }

        return true;
    }

    private bool TryLowerStructBoxing(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.OpCode.Code == CilCode.Box
            && ins.Operand is TypeDefinition { IsValueType: true } boxTypeDef)
        {
            if (AstInterceptions.StructReceiverOf(e.Arguments[0], boxTypeDef) is { } boxReceiver)
            {
                MarkReceiverSeen(e.Arguments[0]);
                result = (LowerStructBox(ins, boxTypeDef, boxReceiver), Width.Int64);
                return true;
            }

            var leaves = StructShapeOfType(boxTypeDef).Size <= 1
                ? [Eval(e.Arguments[0]).Id]
                : StructLeaves(e.Arguments[0], boxTypeDef, ins);
            result = (_core.EmitBox(StructFieldAccess.BoxTypeId(boxTypeDef), leaves), Width.Int64);
            return true;
        }

        result = null;
        return false;
    }

    private bool TryLowerStructCallField(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.OpCode.Code == CilCode.Ldfld
            && e.Arguments[0] is InstructionExpression<CilInstruction> fieldCallExpr
            && IsStructReturnSite(fieldCallExpr.Instruction)
            && fieldCallExpr.Instruction.Operand is IMethodDescriptor fieldCallOperand
            && ResolveCallee(fieldCallOperand) is { } fieldCallCallee
            && fieldCallCallee.DeclaringType is TypeDefinition
            && StructFieldAccess.StructTypeOf(fieldCallCallee.Signature!.ReturnType) is { } fieldCallRetTypeDef
            && StructFieldAccess.FieldOf(StructShapeOfType(fieldCallRetTypeDef), ins) is { } fieldCallField)
        {
            if (!StructFieldAccess.StructReturnNeedsBuffer(fieldCallCallee.Signature!.ReturnType))
            {
                var (oneCellResult, _) = Eval(fieldCallExpr);
                result = (_core.Decode(oneCellResult), fieldCallField.Width);
                return true;
            }

            var retShape = StructShapeOfType(fieldCallRetTypeDef);
            var fieldValues = EmitStructReturningCall(fieldCallExpr, fieldCallCallee, retShape);
            // LeafFieldIndex matches the order of the fieldValues array. The top-level FieldIndex does not.
            var fieldIndex = StructFieldAccess.LeafFieldIndex(
                retShape, StructFieldAccess.CellKeyOf(retShape, fieldCallField));
            result = (fieldValues[fieldIndex], fieldCallField.Width);
            return true;
        }

        result = null;
        return false;
    }

    private bool TryLowerStructCallStore(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.IsStloc()
            && ins.Operand is CilLocalVariable stlocCallDest
            && StructFieldAccess.StructTypeOf(stlocCallDest.VariableType) is { } stlocCallDestTypeDef
            && e.Arguments[0] is InstructionExpression<CilInstruction> stlocCallExpr
            && IsStructReturnSite(stlocCallExpr.Instruction)
            && stlocCallExpr.Instruction.Operand is IMethodDescriptor stlocCallOperand
            && ResolveCallee(stlocCallOperand) is { } stlocCallCallee
            && stlocCallCallee.DeclaringType is TypeDefinition
            && StructFieldAccess.StructTypeOf(stlocCallCallee.Signature!.ReturnType) == stlocCallDestTypeDef)
        {
            if (!StructFieldAccess.StructReturnNeedsBuffer(stlocCallCallee.Signature!.ReturnType))
            {
                var (oneCellStored, _) = Eval(stlocCallExpr);
                if (!TryBindOneCellStruct(stlocCallDest, StructShapeOfType(stlocCallDestTypeDef),
                        _core.Decode(oneCellStored)))
                    throw Unsupported(ins,
                        "A call returning a struct of one cell stored into a local this compiler could not "
                        + "shape is not supported.");

                result = null;
                return true;
            }

            var shape = StructShapeOfType(stlocCallDestTypeDef);
            var fieldValues = EmitStructReturningCall(stlocCallExpr, stlocCallCallee, shape);
            var stlocCallDestPtr = MemoryBackedPointer(stlocCallDest);
            var stlocCallFieldIndex = 0;
            foreach (var leaf in StructFieldAccess.LeafFields(shape))
            {
                if (stlocCallDestPtr is { } ptr)
                    _core.EmitStoreInd(ptr, fieldValues[stlocCallFieldIndex], leaf.Offset);
                else
                    _structFields[(stlocCallDest, leaf.Path)] = fieldValues[stlocCallFieldIndex];
                stlocCallFieldIndex++;
            }

            result = null;
            return true;
        }

        result = null;
        return false;
    }

    private bool TryLowerStructReturn(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Ret || e.Arguments.Count != 1) return false;
        if (_method?.Signature is not { } retSig) return false;
        if (StructFieldAccess.StructTypeOf(retSig.ReturnType) is not { } retTypeDef) return false;
        if (!StructFieldAccess.StructReturnNeedsBuffer(retSig.ReturnType)) return false;

        // The buffer pointer sits one past the flat argument total because a struct parameter takes one slot per leaf.
        var flatArgCount = MetadataFacts.FlatArgumentTotal(_flatArgLayout, ArgFieldCount);

        var shape = StructShapeOfType(retTypeDef);
        var returned = StructLeaves(e.Arguments[0], retTypeDef, ins);
        var bufferPtr = _core.EmitParam(flatArgCount);
        var leafIndex = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
            _core.EmitStoreInd(bufferPtr, returned[leafIndex++], leaf.Offset);

        var placeholder = _core.EmitConst(Value.I64(0));
        _returnValue = placeholder;
        result = (placeholder, Width.Int64);
        return true;
    }

    private TypeDefinition? StackStructTypeOf(Expression<CilInstruction> expression)
    {
        TypeDefinition? type = WholeStructArgumentType(expression);
        if (type is null && StructFieldAccess.TryReceiverLocal(expression, false, out var local))
            type = StructFieldAccess.StructTypeOf(local!.VariableType);
        if (type is null && StructFieldAccess.TryReceiverParameter(expression, false, out var parameter))
            type = StructFieldAccess.StructTypeOf(parameter!.ParameterType);
        if (type is null
            && expression is InstructionExpression<CilInstruction> { Instruction: { OpCode.Code: CilCode.Newobj } built }
            && built.Operand is IMethodDescriptor constructor)
            type = StructFieldAccess.StructCtorTypeOf(constructor);

        return type is not null && StructShapeOfType(type).Size > 1 ? type : null;
    }

    private TypeDefinition? WholeStructArgumentType(Expression<CilInstruction> argExpr)
    {
        if (argExpr is VariableExpression<CilInstruction> stacked
            && TryStackStruct(stacked.Variable, out var kept))
            return kept.Type;

        if (StructFieldAccess.TryReceiverLocal(argExpr, false, out var local)
            && StructFieldAccess.StructTypeOf(local!.VariableType) is { } localType
            && MemoryBackedPointer(local) is not null)
            return localType;

        if (StructFieldAccess.TryReceiverParameter(argExpr, false, out var parameter)
            && StructFieldAccess.StructTypeOf(parameter!.ParameterType) is { } parameterType
            && MemoryBackedPointer(parameter) is not null)
            return parameterType;

        if (argExpr is InstructionExpression<CilInstruction>
            {
                Instruction: { OpCode.Code: CilCode.Ldelem, Operand: TypeDefinition { IsValueType: true } element }
            }
            && StructShapeOfType(element).Size > 1)
            return element;

        if (argExpr is InstructionExpression<CilInstruction> returning
            && IsStructReturnSite(returning.Instruction)
            && returning.Instruction.Operand is IMethodDescriptor returningOperand
            && ResolveCallee(returningOperand) is { Signature: { } returningSignature }
            && StructFieldAccess.StructReturnNeedsBuffer(returningSignature.ReturnType))
            return StructFieldAccess.StructTypeOf(returningSignature.ReturnType);

        return argExpr is InstructionExpression<CilInstruction>
                   {
                       Instruction.OpCode.Code: CilCode.Ldfld
                   }
                   projection
               && projection.Instruction.Operand is IFieldDescriptor { Signature.FieldType: { } fieldType }
               && StructFieldAccess.StructTypeOf(fieldType) is { } projected
            ? projected
            : null;
    }

    private void RejectStructReturnCall(CilInstruction ins)
    {
        // A use of the return buffer that was not handled above must not fall into the generic Call case.
        if (ins.OpCode.Code == CilCode.Call
            && ins.Operand is IMethodDescriptor structRetCallee
            && structRetCallee.DeclaringType is TypeDefinition
            && StructFieldAccess.StructReturnNeedsBuffer(structRetCallee.Signature!.ReturnType))
            throw Unsupported(ins,
                "A struct-returning call used other than a direct field projection or a struct-local assignment is "
                + "not supported.");
    }

    private EClassId? ElementReceiver(Expression<CilInstruction> argExpr, CilInstruction ins)
    {
        if (argExpr is not InstructionExpression<CilInstruction>
            {
                Instruction: { OpCode.Code: CilCode.Ldelema, Operand: ITypeDefOrRef named },
                Arguments: [var held, var at]
            })
            return null;

        if (_core.Module?.CorLibTypeFactory.FromType(named) is not { } element
            || !HostValueLocals.IsOwnTypeReceiver(ins.Operand as IMethodDescriptor, element)
            || ArrayElementCells(named) != 1)
            return null;

        MarkReceiverSeen(argExpr);
        var (array, _) = Eval(held);
        var (index, _) = Eval(at);
        var value = _core.IsHostArray(array)
            ? _core.EmitHostArrayElement(array, index, element)
            : _core.EmitLoadInd(_core.EmitLdElemA(_core.Decode(array), _core.Decode(index)), 0);
        _core.NoteScalarReceiver(value, element.FullName);

        return value;
    }

    private EClassId? ScalarReceiver(
        InstructionExpression<CilInstruction> call, Expression<CilInstruction> argExpr, CilInstruction ins)
    {
        if (ins.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || ins.Operand is not IMethodDescriptor { Signature.HasThis: true, DeclaringType: { } declaring }
            || !ReferenceEquals(argExpr, call.Arguments[0])
            || (CorLibScalars.Of(declaring) is null && !IsHeld(declaring)))
            return null;

        var (address, _) = Eval(argExpr);
        var value = _core.EmitLoadInd(_core.Decode(address), 0);
        _core.NoteScalarReceiver(value, declaring.FullName);

        return value;
    }

    private static bool IsHeld(ITypeDescriptor declaring)
    {
        return (declaring as ITypeDefOrRef)?.ToResolvedSignature() is { } held && HostValueLocals.IsHostSlotType(held);
    }

    private void EvalArguments(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out EClassId[] args, out Width[] argWidths)
    {
        // A scalarized struct argument is expanded into its fields in the flat order of EmitParam.
        if (ins.OpCode.Code is CilCode.Call or CilCode.Callvirt
            || (ins.OpCode.Code == CilCode.Newobj && ins.Operand is IMethodDescriptor constructor
                                                  && StructFieldAccess.StructCtorTypeOf(constructor) is null))
        {
            var flatArgs = new List<EClassId>(e.Arguments.Count);
            var flatWidths = new List<Width>(e.Arguments.Count);
            foreach (var argExpr in e.Arguments)
                if (StructFieldAccess.TryReceiverLocal(argExpr, false, out var argStructLocal)
                    && StructFieldAccess.StructTypeOf(argStructLocal!.VariableType) is { } argStructTypeDef
                    && MemoryBackedPointer(argStructLocal) is null)
                {
                    MarkReceiverSeen(argExpr);
                    var argShape = StructShapeOfType(argStructTypeDef);
                    foreach (var leaf in StructFieldAccess.LeafFields(argShape))
                    {
                        var value = _structFields.TryGetValue((argStructLocal, leaf.Path), out var existing)
                            ? existing
                            : throw Unsupported(ins,
                                $"Struct field {leaf.Path} has no definition in this block. A cross-block scalarized "
                                + $"struct argument is not yet supported.");
                        flatArgs.Add(value);
                        flatWidths.Add(leaf.Width);
                    }
                }
                // An untouched field of a by-value struct parameter comes from its own flat argument slot.
                else if (StructFieldAccess.TryReceiverParameter(argExpr, false, out var argStructParam)
                         && StructFieldAccess.StructTypeOf(argStructParam!.ParameterType) is { } argParamTypeDef
                         && MemoryBackedPointer(argStructParam) is null)
                {
                    MarkReceiverSeen(argExpr);
                    var argParamShape = StructShapeOfType(argParamTypeDef);
                    foreach (var leaf in StructFieldAccess.LeafFields(argParamShape))
                    {
                        flatArgs.Add(_structFields.TryGetValue((argStructParam, leaf.Path), out var written)
                            ? written
                            : InitialParamFieldValue(argStructParam, argParamShape, leaf.Path));
                        flatWidths.Add(leaf.Width);
                    }
                }
                else if (argExpr is InstructionExpression<CilInstruction>
                         {
                             Instruction.OpCode.Code: CilCode.Newobj
                         } constructed
                         && constructed.Instruction.Operand is IMethodDescriptor constructedCtor
                         && StructFieldAccess.StructCtorTypeOf(constructedCtor) is { } constructedType
                         && (StructConstructionLeaves(constructed, constructedType)
                             ?? ConstructedThroughBuffer(constructed, constructedCtor, constructedType))
                             is { } constructedLeaves)
                {
                    var constructedShape = StructShapeOfType(constructedType);
                    var constructedFields = StructFieldAccess.LeafFields(constructedShape).ToArray();
                    for (var i = 0; i < constructedLeaves.Length; i++)
                    {
                        flatArgs.Add(constructedLeaves[i]);
                        flatWidths.Add(constructedFields[i].Width);
                    }
                }
                else if (WholeStructArgumentType(argExpr) is { } wholeArgType)
                {
                    MarkReceiverSeen(argExpr);
                    var wholeLeaves = StructLeaves(argExpr, wholeArgType, ins);
                    var wholeShape = StructShapeOfType(wholeArgType);
                    var wholeIndex = 0;
                    foreach (var leaf in StructFieldAccess.LeafFields(wholeShape))
                    {
                        flatArgs.Add(wholeLeaves[wholeIndex++]);
                        flatWidths.Add(leaf.Width);
                    }
                }
                // A value type's method receives the address of the slot but the member here must receive the value.
                else if (HostValueLocals.ReceiverSlotType(argExpr) is { } receiverSlot
                         && HostValueLocals.IsOwnTypeReceiver(
                             ins.Operand as IMethodDescriptor, receiverSlot))
                {
                    var (slotAddress, _) = Eval(argExpr);
                    var slotValue = _core.EmitLoadInd(_core.Decode(slotAddress), 0);

                    _core.NoteScalarReceiver(slotValue, receiverSlot.FullName);
                    flatArgs.Add(slotValue);
                    flatWidths.Add(Width.Int64);
                }
                // A member called on an array element's address only reads through it and receives the element itself.
                else if (ElementReceiver(argExpr, ins) is { } element)
                {
                    flatArgs.Add(element);
                    flatWidths.Add(Width.Int64);
                }
                else if (BoxReceiver(argExpr, ins) is { } box)
                {
                    flatArgs.Add(box);
                    flatWidths.Add(Width.Int64);
                }
                // Passing the value at the address is safe because scalar members write nothing through it and held
                // writes go into the box.
                else if (ScalarReceiver(e, argExpr, ins) is { } scalar)
                {
                    flatArgs.Add(scalar);
                    flatWidths.Add(Width.Int64);
                }
                else if (argExpr is InstructionExpression<CilInstruction>
                         {
                             Instruction.OpCode.Code: CilCode.Unbox_Any
                         } unboxArgExpr
                         && unboxArgExpr.Instruction.Operand is TypeDefinition { IsValueType: true } unboxArgType
                         && StructShapeOfType(unboxArgType) is { Size: > 1 } unboxArgShape)
                {
                    var (boxedArg, _) = Eval(unboxArgExpr.Arguments[0]);
                    var leaves = StructFieldAccess.LeafFields(unboxArgShape).ToList();
                    var unboxed = _core.EmitUnbox(StructFieldAccess.BoxTypeId(unboxArgType),
                        _core.Decode(boxedArg), leaves.Count);

                    for (var leaf = 0; leaf < leaves.Count; leaf++)
                    {
                        flatArgs.Add(unboxed[leaf]);
                        flatWidths.Add(leaves[leaf].Width);
                    }
                }
                else if (argExpr is InstructionExpression<CilInstruction>
                         {
                             Instruction.OpCode.Code: CilCode.Call
                         } structCallArg
                         && structCallArg.Instruction.Operand is IMethodDescriptor structCallCallee
                         && structCallCallee.DeclaringType is TypeDefinition
                         && StructFieldAccess.StructReturnNeedsBuffer(structCallCallee.Signature!.ReturnType)
                         && StructFieldAccess.StructTypeOf(structCallCallee.Signature!.ReturnType)
                             is { } structCallRetType)
                {
                    var structCallShape = StructShapeOfType(structCallRetType);
                    var structCallValues =
                        EmitStructReturningCall(structCallArg, structCallCallee, structCallShape);
                    var structCallLeaf = 0;
                    foreach (var leaf in StructFieldAccess.LeafFields(structCallShape))
                    {
                        flatArgs.Add(structCallValues[structCallLeaf++]);
                        flatWidths.Add(leaf.Width);
                    }
                }
                else
                {
                    var (argId, argWidth) = Eval(argExpr);
                    flatArgs.Add(_core.Decode(argId));
                    flatWidths.Add(argWidth);
                }

            args = [.. flatArgs];
            argWidths = [.. flatWidths];
        }
        else
        {
            args = new EClassId[e.Arguments.Count];
            argWidths = new Width[e.Arguments.Count];
            for (var i = 0; i < args.Length; i++)
            {
                var (argId, argWidth) = Eval(e.Arguments[i]);
                args[i] = _core.Decode(argId);
                argWidths[i] = argWidth;
            }
        }
    }
}
