using AsmResolver.DotNet;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Select.Lowering;

// This model has one value per class and a struct wider than one cell is therefore read as its leaves.
internal sealed partial class BlockLowerer
{
    private bool TryStackStruct(IVariable variable, out (TypeDefinition Type, EClassId[] Leaves) held)
    {
        return _stackStructs.TryGetValue(variable, out held);
    }

    private EClassId[] StructLeaves(
        Expression<CilInstruction> node, TypeDefinition structType, CilInstruction ins)
    {
        if (node is VariableExpression<CilInstruction> stacked
            && TryStackStruct(stacked.Variable, out var kept)
            && kept.Type == structType)
            return kept.Leaves;

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldfld } objectField
            && objectField.Arguments.Count == 1
            && MetadataFacts.HasObjectReceiver(objectField.Instruction)
            && objectField.Instruction.Operand is IFieldDescriptor { Signature: { } fieldSignature }
            && StructFieldAccess.StructTypeOf(fieldSignature.FieldType) == structType)
        {
            var fieldShape = StructShapeOfType(structType);
            var holder = _core.Decode(Eval(objectField.Arguments[0]).Id);
            var fieldOffset = FieldOffset(objectField.Instruction);

            return
            [
                .. StructFieldAccess.LeafFields(fieldShape)
                    .Select(leaf => _core.EmitLoadInd(holder, fieldOffset + leaf.Offset))
            ];
        }

        if (node is InstructionExpression<CilInstruction> called
            && IsStructReturnSite(called.Instruction)
            && called.Instruction.Operand is IMethodDescriptor rawCallee
            && ResolveCallee(rawCallee) is { Signature: { } signature } callee
            && StructFieldAccess.StructTypeOf(signature.ReturnType) == structType
            && StructFieldAccess.StructReturnNeedsBuffer(signature.ReturnType))
            return EmitStructReturningCall(called, callee, StructShapeOfType(structType));

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldelem } element
            && element.Instruction.Operand is TypeDefinition { IsValueType: true } elementStruct
            && ReferenceEquals(elementStruct, structType)
            && element.Arguments.Count == 2)
        {
            var elementShape = StructShapeOfType(structType);
            var elementArray = _core.Decode(Eval(element.Arguments[0]).Id);
            var elementIndex = _core.Decode(Eval(element.Arguments[1]).Id);
            var elementAddress = _core.EmitLdElemA(elementArray, elementIndex, elementShape.Size);

            return
            [
                .. StructFieldAccess.LeafFields(elementShape)
                    .Select(leaf => _core.EmitLoadInd(elementAddress, leaf.Offset))
            ];
        }

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldsfld } staticRead
            && staticRead.Instruction.Operand is IFieldDescriptor { Signature: { } staticSignature }
            && StructFieldAccess.StructTypeOf(staticSignature.FieldType) == structType)
        {
            var staticShape = StructShapeOfType(structType);
            var staticAddress = _core.EmitLoadStaticAddr(StaticOffset(staticRead.Instruction));

            return
            [
                .. StructFieldAccess.LeafFields(staticShape)
                    .Select(leaf => _core.EmitLoadInd(staticAddress, leaf.Offset))
            ];
        }

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldfld } projected
            && projected.Arguments is [InstructionExpression<CilInstruction>
            {
                Instruction: { OpCode.Code: CilCode.Ldsflda, Operand: IFieldDescriptor { Signature: { } holding } }
                staticHolder
            }]
            && StructFieldAccess.StructTypeOf(holding.FieldType) is { } holderType
            && StructFieldAccess.AnyFieldOf(StructShapeOfType(holderType), projected.Instruction)
                is { Nested: { } nested } projectedField
            && projected.Instruction.Operand is IFieldDescriptor { Signature: { } projectedSignature }
            && StructFieldAccess.StructTypeOf(projectedSignature.FieldType) == structType)
        {
            var holderAddress = _core.EmitLoadStaticAddr(StaticOffset(staticHolder));

            return
            [
                .. StructFieldAccess.LeafFields(nested)
                    .Select(leaf => _core.EmitLoadInd(holderAddress, projectedField.Offset + leaf.Offset))
            ];
        }

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldobj } read
            && read.Instruction.Operand is TypeDefinition { IsValueType: true } addressedStruct
            && ReferenceEquals(addressedStruct, structType)
            && read.Arguments.Count == 1)
        {
            var addressedShape = StructShapeOfType(structType);
            var addressed = _core.Decode(Eval(read.Arguments[0]).Id);

            return
            [
                .. StructFieldAccess.LeafFields(addressedShape)
                    .Select(leaf => _core.EmitLoadInd(addressed, leaf.Offset))
            ];
        }

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Newobj } built
            && built.Instruction.Operand is IMethodDescriptor builtCtor
            && StructFieldAccess.StructCtorTypeOf(builtCtor) == structType
            && StructConstructionLeaves(built, structType) is { } constructed)
            return constructed;

        if (node is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Newobj } through
            && through.Instruction.Operand is IMethodDescriptor throughCtor
            && StructFieldAccess.StructCtorTypeOf(throughCtor) == structType
            && ConstructedThroughBuffer(through, throughCtor, structType) is { } viaBuffer)
            return viaBuffer;

        var source = ReturnedStructSource(node, structType);
        if (source is null)
            return NestedLeaves(node, structType, ins)
                   ?? OneCellLeaves(node, structType)
                   ?? throw Unsupported(ins,
                       $"A whole value of struct type '{structType.FullName}' is read here from something that is not "
                       + "a local, a parameter, a field projection off one or a construction of it.");

        MarkReceiverSeen(node);
        var (receiver, receiverShape, baseOffset, prefix) = source.Value;
        var shape = StructShapeOfType(structType);
        var pointer = MemoryBackedPointer(receiver);
        return
        [
            .. StructFieldAccess.LeafFields(shape).Select(leaf => pointer is { } ptr
                ? _core.EmitLoadInd(ptr, baseOffset + leaf.Offset)
                : _structFields.TryGetValue((receiver, prefix + leaf.Path), out var bound)
                    ? bound
                    : receiver is Parameter incoming
                        ? InitialParamFieldValue(incoming, receiverShape, prefix + leaf.Path)
                        : _core.EmitConst(Value.I64(0)))
        ];
    }

    private EClassId[]? OneCellLeaves(Expression<CilInstruction> node, TypeDefinition structType)
    {
        return StructShapeOfType(structType).Size == 1 ? [Eval(node).Id] : null;
    }

    private EClassId[]? NestedLeaves(Expression<CilInstruction> node, TypeDefinition structType, CilInstruction ins)
    {
        if (node is not InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldfld } read
            || read.Arguments.Count != 1
            || MetadataFacts.HasObjectReceiver(read.Instruction)
            || read.Instruction.Operand is not IFieldDescriptor { DeclaringType: ITypeDefOrRef declaring }
            || declaring.ResolveDefinition() is not { IsValueType: true } ownerType)
            return null;

        var ownerShape = StructShapeOfType(ownerType);
        var shape = StructShapeOfType(structType);
        if (StructFieldAccess.AnyFieldOf(ownerShape, read.Instruction) is not { Nested: { } nested } field
            || nested.Size != shape.Size)
            return null;

        List<int> offsets = [.. StructFieldAccess.LeafFields(ownerShape).Select(leaf => leaf.Offset)];
        var whole = StructLeaves(read.Arguments[0], ownerType, ins);

        return
        [
            .. StructFieldAccess.LeafFields(shape).Select(leaf => whole[offsets.IndexOf(field.Offset + leaf.Offset)])
        ];
    }

    private EClassId[]? ConstructedThroughBuffer(
        InstructionExpression<CilInstruction> built, IMethodDescriptor constructor, TypeDefinition structType)
    {
        var callee = ResolveCallee(constructor);
        if (_internalCallee?.Invoke(callee) is not int calleeIndex) return null;
        if (_returnBufferOffsets?.TryGetValue(built.Instruction, out var bufferOffset) is not true) return null;

        var pointer = _core.FrameAddrNode(bufferOffset);
        List<EClassId> flat = [pointer];
        List<Width> widths = [Width.Int64];
        var parameterTypes = callee.Signature?.ParameterTypes;
        for (var i = 0; i < built.Arguments.Count; i++)
        {
            var declared = parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null;
            if (declared is not null && StructFieldAccess.StructTypeOf(declared) is { } argumentStruct)
            {
                foreach (var leaf in StructLeaves(built.Arguments[i], argumentStruct, built.Instruction))
                {
                    flat.Add(leaf);
                    widths.Add(Width.Int64);
                }

                continue;
            }

            var (argument, width) = Eval(built.Arguments[i]);
            flat.Add(_core.Decode(argument));
            widths.Add(width);
        }

        // A constructor may read a field before writing it and the buffer still contains the site's last construction.
        var leaves = StructFieldAccess.LeafFields(StructShapeOfType(structType)).ToList();
        foreach (var leaf in leaves) _core.EmitStoreInd(pointer, _core.EmitConst(Value.I64(0)), leaf.Offset);

        EClassId[] arguments = [.. flat];
        TruncateCallArgs(callee, arguments, [.. widths], built.Instruction);
        _core.EmitCall(calleeIndex, arguments);

        return [.. leaves.Select(leaf => _core.EmitLoadInd(pointer, leaf.Offset))];
    }

    private EClassId[]? StructConstructionLeaves(
        InstructionExpression<CilInstruction> built, TypeDefinition structType)
    {
        var shape = StructShapeOfType(structType);
        if (built.Instruction.Operand is not MethodDefinition positional) return null;
        if (!StructFieldAccess.TryTrivialPositionalCtor(positional, shape, out var stores)) return null;

        var parameters = positional.Signature?.ParameterTypes;
        if (parameters is null || parameters.Count != built.Arguments.Count) return null;

        // Check every store before evaluating any argument. A refusal then leaves nothing to evaluate twice.
        var seen = new HashSet<int>();
        foreach (var field in shape.Fields)
        {
            if (!seen.Add(field.Offset)) continue;

            var stored = StructFieldAccess.LastStoreTo(stores!, field);
            if (stored is null || stored.IsZero) continue;

            var argIndex = stored.ArgIndex - 1;
            if (argIndex < 0 || argIndex >= parameters.Count) return null;

            var argumentStruct = StructFieldAccess.StructTypeOf(parameters[argIndex]);
            if ((field.Nested is null) != (argumentStruct is null)) return null;
            if (field.Nested is not null
                && StructFieldAccess.LeafFields(StructShapeOfType(argumentStruct!)).Count()
                != StructFieldAccess.LeafFields(field.Nested).Count())
                return null;
        }

        var arguments = new EClassId[built.Arguments.Count][];
        for (var i = 0; i < built.Arguments.Count; i++)
            arguments[i] = StructFieldAccess.StructTypeOf(parameters[i]) is { } argumentType
                ? StructLeaves(built.Arguments[i], argumentType, built.Instruction)
                : [_core.Decode(Eval(built.Arguments[i]).Id)];

        List<EClassId> leaves = [];
        seen.Clear();
        foreach (var field in shape.Fields)
        {
            if (!seen.Add(field.Offset)) continue;

            var stored = StructFieldAccess.LastStoreTo(stores!, field);
            if (stored is null || stored.IsZero)
            {
                var cells = field.Nested is null ? 1 : StructFieldAccess.LeafFields(field.Nested).Count();
                for (var i = 0; i < cells; i++)
                    leaves.Add(_core.EmitConst(Value.I64(0)));

                continue;
            }

            // The constructor counts its receiver as argument zero.
            leaves.AddRange(arguments[stored.ArgIndex - 1]);
        }

        return [.. leaves];
    }

    private (object Receiver, StructShape Shape, int Offset, string Prefix)? ReturnedStructSource(
        Expression<CilInstruction> returned, TypeDefinition retTypeDef)
    {
        if (StructFieldAccess.TryReceiverLocal(returned, false, out var bareLocal)
            && StructFieldAccess.StructTypeOf(bareLocal!.VariableType) == retTypeDef)
            return (bareLocal, StructShapeOfType(retTypeDef), 0, string.Empty);

        if (StructFieldAccess.TryReceiverParameter(returned, false, out var bareParam)
            && StructFieldAccess.StructTypeOf(bareParam!.ParameterType) == retTypeDef)
            return (bareParam, StructShapeOfType(retTypeDef), 0, string.Empty);

        if (returned is not InstructionExpression<CilInstruction>
                {
                    Instruction.OpCode.Code: CilCode.Ldfld
                }
                projection)
            return null;

        if (StructFieldAccess.TryReceiverLocal(projection.Arguments[0], false, out var ownerLocal)
            && StructFieldAccess.StructTypeOf(ownerLocal!.VariableType) is { } ownerLocalType)
            return Projection(ownerLocal, ownerLocalType);

        return StructFieldAccess.TryReceiverParameter(projection.Arguments[0], false, out var ownerParam)
               && OwningStructOf(ownerParam!) is { } ownerParamType
            ? Projection(ownerParam!, ownerParamType)
            : null;

        (object, StructShape, int, string)? Projection(object owner, TypeDefinition ownerType)
        {
            var ownerShape = StructShapeOfType(ownerType);
            return StructFieldAccess.AnyFieldOf(ownerShape, projection.Instruction) is
                       { Nested: not null } field
                   && field.Nested!.Size == StructShapeOfType(retTypeDef).Size
                ? (owner, ownerShape, field.Offset, field.Name + ".")
                : null;
        }
    }

    private static TypeDefinition? OwningStructOf(Parameter parameter)
    {
        return StructFieldAccess.StructTypeOf(parameter.ParameterType)
               ?? StructFieldAccess.ByRefStructTypeOf(parameter.ParameterType);
    }
}
