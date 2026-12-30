using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// A struct built by a constructor is lowered as its arguments in field order and the whole value never exists.
internal sealed partial class BlockLowerer
{
    private bool TryLowerStructConstructorCall(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.OpCode.Code == CilCode.Call
            && ins.Operand is IMethodDescriptor ctorCallee
            && StructFieldAccess.StructCtorTypeOf(ctorCallee) is { } ctorStructType)
        {
            var ctorShape = StructShapeOfType(ctorStructType);

            if (!StructFieldAccess.TryTrivialPositionalCtor((MethodDefinition)ctorCallee, ctorShape,
                    out var ctorStores))
            {
                result = null;
                return false;
            }

            // Argument 0 is the receiver and the rest are numbered as TryTrivialPositionalCtor numbers them.
            var ctorArgs = new EClassId[e.Arguments.Count];
            for (var i = 1; i < e.Arguments.Count; i++)
            {
                if (ArgumentTypeOf(ctorCallee, i) is { } declaredArg
                    && StructFieldAccess.StructTypeOf(declaredArg) is not null)
                    continue;
                var (argId, _) = Eval(e.Arguments[i]);
                ctorArgs[i] = _core.Decode(argId);
            }

            var ctorNested = NestedCtorArguments(ctorStores!, ctorCallee, e.Arguments, 0, ins);

            // Stores are a list because union fields share a cell and the last store wins.
            if (StructFieldAccess.TryReceiverLocal(e.Arguments[0], true, out var ctorLocal)
                && StructFieldAccess.StructTypeOf(ctorLocal!.VariableType) == ctorStructType)
            {
                var ctorLocalPtr = MemoryBackedPointer(ctorLocal);
                foreach (var store in ctorStores!)
                    PlaceCtorStore(store, ctorShape, ctorArgs, ctorNested, ctorLocalPtr, ctorLocal);
                result = null;
                return true;
            }

            if (StructFieldAccess.TryReceiverParameter(e.Arguments[0], true, out var ctorParam)
                && StructFieldAccess.StructTypeOf(ctorParam!.ParameterType) == ctorStructType)
            {
                var ctorParamPtr = MemoryBackedPointer(ctorParam);
                foreach (var store in ctorStores!)
                    PlaceCtorStore(store, ctorShape, ctorArgs, ctorNested, ctorParamPtr, ctorParam);
                result = null;
                return true;
            }

            var (ctorAddr, _) = Eval(e.Arguments[0]);
            var ctorAddrMaterialized = _core.Decode(ctorAddr);
            foreach (var store in ctorStores!)
                PlaceCtorStore(store, ctorShape, ctorArgs, ctorNested, ctorAddrMaterialized, null);
            result = null;
            return true;
        }

        result = null;
        return false;
    }

    private EClassId CtorStoreValue(StructCtorStore store, EClassId[] args)
    {
        return store.IsZero ? _core.EmitConst(Value.I64(0)) : args[store.ArgIndex];
    }

    private static TypeSignature? ArgumentTypeOf(IMethodDescriptor callee, int index)
    {
        var parameters = callee.Signature?.ParameterTypes;
        return parameters is not null && index - 1 >= 0 && index - 1 < parameters.Count
            ? parameters[index - 1]
            : null;
    }

    private void PlaceCtorStore(
        StructCtorStore store, StructShape shape, EClassId[] args,
        IReadOnlyDictionary<int, EClassId[]> nested, EClassId? pointer, object? receiver)
    {
        if (store.Field.Nested is not { } inner)
        {
            var value = CtorStoreValue(store, args);
            if (pointer is { } cell)
                _core.EmitStoreInd(cell, value, store.Field.Offset);
            else if (receiver is not null)
                _structFields[(receiver, StructFieldAccess.CellKeyOf(shape, store.Field))] = value;
            return;
        }

        var leafIndex = 0;
        foreach (var leaf in StructFieldAccess.LeafFields(inner))
        {
            var value = store.IsZero || !nested.TryGetValue(store.ArgIndex, out var read)
                ? _core.EmitConst(Value.I64(0))
                : read[leafIndex];
            if (pointer is { } cell)
                _core.EmitStoreInd(cell, value, store.Field.Offset + leaf.Offset);
            else if (receiver is not null)
                _structFields[(receiver, $"{store.Field.Name}.{leaf.Path}")] = value;
            leafIndex++;
        }
    }

    private Dictionary<int, EClassId[]> NestedCtorArguments(
        IReadOnlyList<StructCtorStore> stores, IMethodDescriptor callee,
        IList<Expression<CilInstruction>> arguments, int shift, CilInstruction ins)
    {
        Dictionary<int, EClassId[]> nested = [];
        var declared = callee.Signature?.ParameterTypes;
        foreach (var store in stores)
        {
            if (store.Field.Nested is null || store.IsZero) continue;

            var index = store.ArgIndex - shift;
            var parameter = store.ArgIndex - 1;
            if (index < 0 || index >= arguments.Count) continue;
            if (declared is null || parameter < 0 || parameter >= declared.Count
                || StructFieldAccess.StructTypeOf(declared[parameter]) is not { } nestedType)
                throw Unsupported(ins,
                    "A struct constructor stores a whole struct this compiler cannot name into one of "
                    + "its own fields.");

            nested[store.ArgIndex] = StructLeaves(arguments[index], nestedType, ins);
        }

        return nested;
    }

    private bool TryLowerNewObjField(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.OpCode.Code == CilCode.Ldfld
            && e.Arguments[0] is InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Newobj
            } newobjExpr
            && newobjExpr.Instruction.Operand is IMethodDescriptor newobjCtor
            && StructFieldAccess.StructCtorTypeOf(newobjCtor) is { } newobjStructType
            && StructFieldAccess.FieldOf(StructShapeOfType(newobjStructType), ins) is { } newobjField)
        {
            var newobjShape = StructShapeOfType(newobjStructType);
            if (!StructFieldAccess.TryTrivialPositionalCtor((MethodDefinition)newobjCtor, newobjShape,
                    out var newobjStores))
            {
                var built = StructLeaves(e.Arguments[0], newobjStructType, ins);
                var leaf = StructFieldAccess.LeafFieldIndex(
                    newobjShape, StructFieldAccess.CellKeyOf(newobjShape, newobjField));
                result = (built[leaf], newobjField.Width);
                return true;
            }

            if (StructFieldAccess.LastStoreTo(newobjStores!, newobjField) is not { } newobjStore)
                throw Unsupported(ins,
                    "A struct constructor whose body is not a trivial positional field assignment is not supported.");

            // ArgIndex counts this but the newobj arguments do not include it.
            var newobjMaterialized = newobjStore.IsZero
                ? _core.EmitConst(Value.I64(0))
                : _core.Decode(Eval(newobjExpr.Arguments[newobjStore.ArgIndex - 1]).Id);
            result = (newobjMaterialized, newobjField.Width);
            return true;
        }

        result = null;
        return false;
    }

    private bool TryLowerNewObjectIntoLocal(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.IsStloc()
            && ins.Operand is CilLocalVariable newObjDest
            && StructFieldAccess.StructTypeOf(newObjDest.VariableType) is { } newObjDestType
            && e.Arguments.Count == 1
            && e.Arguments[0] is InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Newobj
            } newObjStore
            && newObjStore.Instruction.Operand is MethodDefinition newObjStoreCtor
            && StructFieldAccess.StructCtorTypeOf(newObjStoreCtor) == newObjDestType)
        {
            var newObjShape = StructShapeOfType(newObjDestType);

            if (!StructFieldAccess.TryTrivialPositionalCtor(newObjStoreCtor, newObjShape, out var newObjStores))
            {
                result = null;
                return false;
            }

            // The arguments of a newobj have no receiver. The numbering of the stores is one ahead of this list.
            var newObjArgs = new EClassId[newObjStore.Arguments.Count + 1];
            for (var i = 1; i < newObjArgs.Length; i++)
            {
                if (ArgumentTypeOf(newObjStoreCtor, i) is { } declared
                    && StructFieldAccess.StructTypeOf(declared) is not null)
                    continue;
                newObjArgs[i] = _core.Decode(Eval(newObjStore.Arguments[i - 1]).Id);
            }

            var newObjNested =
                NestedCtorArguments(newObjStores!, newObjStoreCtor, newObjStore.Arguments, 1, ins);

            // The stores run in body order so that a shared union cell ends with its last store. A field the
            // constructor does not set keeps its zero.
            var newObjDestPtr = MemoryBackedPointer(newObjDest);
            foreach (var store in newObjStores!)
            {
                if (!store.IsZero
                    && (store.ArgIndex - 1 < 0 || store.ArgIndex - 1 >= newObjStore.Arguments.Count))
                    continue;
                PlaceCtorStore(store, newObjShape, newObjArgs, newObjNested, newObjDestPtr, newObjDest);
            }

            result = null;
            return true;
        }

        result = null;
        return false;
    }
}
