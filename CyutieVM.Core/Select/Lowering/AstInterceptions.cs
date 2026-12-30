using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Applies the interceptions both lowering drivers make over Echo's AST.</summary>
internal static class AstInterceptions
{
    private const string FieldUse = "field";

    private const string CopyUse = "copy";

    public static Width CalliReturnWidth(CilInstruction ins)
    {
        return ins.Operand is StandAloneSignature { Signature: MethodSignature signature }
            ? WidthInference.WidthOf(signature.ReturnType)
            : Width.Int64;
    }

    /// <summary>
    ///     Gets the scalarized local or parameter that <paramref name="argument" /> loads when it has the requested
    ///     type.
    /// </summary>
    public static object? StructReceiverOf(Expression<CilInstruction> argument, TypeDefinition type)
    {
        if (StructFieldAccess.TryReceiverLocal(argument, false, out var local)
            && StructFieldAccess.StructTypeOf(local!.VariableType) == type)
            return local;

        if (StructFieldAccess.TryReceiverParameter(argument, false, out var parameter)
            && StructFieldAccess.StructTypeOf(parameter!.ParameterType) == type)
            return parameter;

        return null;
    }

    /// <summary>Binds each variable of a dup'd field address to that field.</summary>
    public static bool TryBindFieldAlias(
        IStatementScope scope, AssignmentStatement<CilInstruction> assignment, out bool bound)
    {
        bound = false;
        if (!StructFieldAccess.TryFieldAddressDup(assignment.Expression, out var ldflda, out var local,
                out var parameter))
            return false;

        var typeDef = local is not null
            ? StructFieldAccess.StructTypeOf(local.VariableType)
            : StructFieldAccess.ReceiverStructType(parameter!);
        if (typeDef is null
            || StructFieldAccess.FieldOf(scope.Shapes.StructShapeOfType(typeDef), ldflda!) is not { } field)
            return true;

        object receiver = local is not null ? local : parameter!;
        var alias = new FieldAlias(receiver, scope.Shapes.StructShapeOfType(typeDef), field);
        foreach (var variable in assignment.Variables)
            scope.FieldAliases[variable] = alias;

        bound = true;
        return true;
    }

    public static bool TryStoreLocalField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins)
    {
        if (ins.OpCode.Code != CilCode.Stfld
            || !StructFieldAccess.TryReceiverChain(e.Arguments[0], true, out var root, out var path)
            || root is not CilLocalVariable local
            || scope.Shapes.StructShapeOf(local.VariableType) is not { } shape
            || !StructFieldAccess.TryResolveLeafField(shape, path!, ins, out _, out var dotted, out var offset))
            return false;

        StoreField(scope, e, ins, local, dotted, offset);
        return true;
    }

    public static bool TryLoadLocalField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Ldfld
            || !StructFieldAccess.TryReceiverChain(e.Arguments[0], false, out var root, out var path)
            || root is not CilLocalVariable local
            || scope.Shapes.StructShapeOf(local.VariableType) is not { } shape
            || !StructFieldAccess.TryResolveLeafField(shape, path!, ins, out var field, out var dotted,
                out var offset))
            return false;

        if (scope.RegionOf(local) is { } pointer)
        {
            scope.MarkSeen(e.Arguments[0]);
            result = (scope.Core.EmitLoadInd(pointer, offset), field!.Width);
            return true;
        }

        var value = scope.StructFields.TryGetValue((local, dotted), out var existing)
            ? existing
            : scope.UndefinedField(local, dotted, ins, FieldUse);
        scope.MarkSeen(e.Arguments[0]);
        scope.Note(value, ins);
        result = (value, field!.Width);
        return true;
    }

    public static bool TryStoreParameterField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins)
    {
        if (ins.OpCode.Code != CilCode.Stfld
            || !StructFieldAccess.TryReceiverChain(e.Arguments[0], true, out var root, out var path)
            || root is not Parameter parameter
            || StructFieldAccess.StructTypeOf(parameter.ParameterType) is not { } typeDef
            || !StructFieldAccess.TryResolveLeafField(scope.Shapes.StructShapeOfType(typeDef), path!, ins, out _,
                out var dotted, out var offset))
            return false;

        StoreField(scope, e, ins, parameter, dotted, offset);
        return true;
    }

    public static bool TryLoadParameterField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Ldfld
            || !StructFieldAccess.TryReceiverChain(e.Arguments[0], false, out var root, out var path)
            || root is not Parameter parameter
            || StructFieldAccess.StructTypeOf(parameter.ParameterType) is not { } typeDef
            || !StructFieldAccess.TryResolveLeafField(scope.Shapes.StructShapeOfType(typeDef), path!, ins,
                out var field, out var dotted, out var offset))
            return false;

        if (scope.RegionOf(parameter) is { } pointer)
        {
            scope.MarkSeen(e.Arguments[0]);
            result = (scope.Core.EmitLoadInd(pointer, offset), field!.Width);
            return true;
        }

        var value = scope.StructFields.TryGetValue((parameter, dotted), out var existing)
            ? existing
            : scope.InitialParamField(parameter, scope.Shapes.StructShapeOfType(typeDef), dotted);
        scope.StructFields[(parameter, dotted)] = value;
        scope.MarkSeen(e.Arguments[0]);
        scope.Note(value, ins);
        result = (value, field!.Width);
        return true;
    }

    /// <summary>Lowers a compound assignment's write through a dup'd field address.</summary>
    public static bool TryStoreAliasedField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins)
    {
        if (ins.OpCode.Code is not (CilCode.Stind_I4 or CilCode.Stind_I8)
            || e.Arguments[0] is not VariableExpression<CilInstruction> address
            || !scope.FieldAliases.TryGetValue(address.Variable, out var alias))
            return false;

        var (storeValue, _) = scope.Eval(e.Arguments[1]);
        var materialized = scope.Core.Decode(storeValue);
        scope.Note(materialized, ins);
        if (scope.RegionOf(alias.Receiver) is { } pointer)
            scope.Note(scope.Core.EmitStoreInd(pointer, materialized, alias.Field.Offset), ins);
        else
            scope.StructFields[(alias.Receiver, alias.Field.Name)] = materialized;

        return true;
    }

    /// <summary>Lowers a compound assignment's read through a dup'd field address.</summary>
    public static bool TryLoadAliasedField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code is not (CilCode.Ldind_I4 or CilCode.Ldind_I8)
            || e.Arguments[0] is not VariableExpression<CilInstruction> address
            || !scope.FieldAliases.TryGetValue(address.Variable, out var alias))
            return false;

        if (scope.RegionOf(alias.Receiver) is { } pointer)
        {
            var loaded = scope.Core.EmitLoadInd(pointer, alias.Field.Offset);
            scope.Note(loaded, ins);
            result = (loaded, alias.Field.Width);
            return true;
        }

        var value = scope.StructFields.TryGetValue((alias.Receiver, alias.Field.Name), out var existing)
            ? existing
            : alias.Receiver is Parameter parameter
                ? scope.InitialParamField(parameter, alias.Shape, alias.Field.Name)
                : scope.UndefinedField(alias.Receiver, alias.Field.Name, ins, FieldUse);
        scope.StructFields[(alias.Receiver, alias.Field.Name)] = value;
        scope.Note(value, ins);
        result = (value, alias.Field.Width);
        return true;
    }

    public static bool TryCopyStruct(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins)
    {
        if (!ins.IsStloc()
            || ins.Operand is not CilLocalVariable destination
            || !StructFieldAccess.TryReceiverLocal(e.Arguments[0], false, out var source)
            || StructFieldAccess.StructTypeOf(source!.VariableType) is not { } typeDef
            || StructFieldAccess.StructTypeOf(destination.VariableType) != typeDef)
            return false;

        scope.MarkSeen(e.Arguments[0]);
        var shape = scope.Shapes.StructShapeOfType(typeDef);
        var destinationPointer = scope.RegionOf(destination);
        var sourcePointer = scope.RegionOf(source);
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
        {
            var value = sourcePointer is { } sourceCell
                ? scope.Core.EmitLoadInd(sourceCell, leaf.Offset)
                : scope.StructFields.TryGetValue((source, leaf.Path), out var existing)
                    ? existing
                    : scope.UndefinedField(source, leaf.Path, ins, CopyUse);
            scope.Note(value, ins);
            if (destinationPointer is { } destinationCell)
                scope.Core.EmitStoreInd(destinationCell, value, leaf.Offset);
            else
                scope.StructFields[(destination, leaf.Path)] = value;
        }

        return true;
    }

    /// <summary>Lowers <c>initobj</c> over a struct of the same module.</summary>
    public static bool TryZeroStruct(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins)
    {
        if (ins.Operand is not TypeDefinition { IsValueType: true } typeDef) return false;

        var shape = scope.Shapes.StructShapeOfType(typeDef);
        if (StructFieldAccess.TryReceiverLocal(e.Arguments[0], true, out var local)
            && StructFieldAccess.StructTypeOf(local!.VariableType) == typeDef)
        {
            ZeroLeaves(scope, local, shape, ins);
            return true;
        }

        if (StructFieldAccess.TryReceiverParameter(e.Arguments[0], true, out var parameter)
            && StructFieldAccess.StructTypeOf(parameter!.ParameterType) == typeDef)
        {
            ZeroLeaves(scope, parameter, shape, ins);
            return true;
        }

        var (address, _) = scope.Eval(e.Arguments[0]);
        var materialized = scope.Core.Decode(address);
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
        {
            var store = scope.Core.EmitStoreInd(materialized, scope.Core.EmitConst(Value.I64(0)), leaf.Offset);
            scope.Note(store, ins);
        }

        return true;
    }

    public static bool TryLowerTypeOf(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Call
            || ins.Operand is not IMethodDescriptor callee
            || !ReflectionSiteLowering.IsGetTypeFromHandle(callee)
            || e.Arguments[0] is not InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Ldtoken
            } token)
            return false;

        var typeId = ReflectionSiteLowering.TypeofTypeId(token.Instruction.Operand, scope.ObjectShapes)
                     ?? throw scope.Unsupported(ins,
                         "typeof(T) over an unresolvable/constructed-generic type is not supported.");
        var typeToken = scope.Core.EmitTypeof(typeId);
        scope.Note(typeToken, ins);
        result = (typeToken, Width.Int64);
        return true;
    }

    public static bool TryLoadUnboxedField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins, out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Ldfld
            || e.Arguments[0] is not InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Unbox or CilCode.Unbox_Any
            } unbox
            || unbox.Instruction.Operand is not TypeDefinition { IsValueType: true } typeDef
            || StructFieldAccess.FieldOf(scope.Shapes.StructShapeOfType(typeDef), ins) is not { } field)
            return false;

        var (boxed, _) = scope.Eval(unbox.Arguments[0]);
        var boxedMaterialized = scope.Core.Decode(boxed);

        var shape = scope.Shapes.StructShapeOfType(typeDef);
        var leafCount = StructFieldAccess.LeafFields(shape).Count();
        var index = StructFieldAccess.LeafFieldIndex(shape, StructFieldAccess.CellKeyOf(shape, field));

        var unboxed = scope.Core.EmitUnbox(StructFieldAccess.BoxTypeId(typeDef), boxedMaterialized, leafCount);
        scope.Note(unboxed[index], ins);
        result = (unboxed[index], field.Width);
        return true;
    }

    /// <summary>Merges the values of a diamond's two arms into a select on the branch condition.</summary>
    public static EClassId SelectMerge(
        LiftCore core, EClassId condition, bool isBrTrue, EClassId branchTaken, EClassId fallThrough,
        CilInstruction branch)
    {
        // The select picks argument 1 when the compare holds and argument 2 otherwise.
        EClassId compare;
        EClassId whenTrue, whenFalse;
        if (core.IsPendingCompare(condition))
        {
            compare = condition;
            (whenTrue, whenFalse) = isBrTrue ? (branchTaken, fallThrough) : (fallThrough, branchTaken);
        }
        else
        {
            // A raw value is compared with zero. The result holds where brtrue does not take the branch.
            compare = core.EmitZeroCompare(condition);
            core.RecordProvenance(compare, branch);
            (whenTrue, whenFalse) = isBrTrue ? (fallThrough, branchTaken) : (branchTaken, fallThrough);
        }

        // A compare that only sets flags is turned into 0 or 1 because both arms feed the select.
        var materializedTrue = core.Decode(whenTrue);
        core.RecordProvenance(materializedTrue, branch);
        var materializedFalse = core.Decode(whenFalse);
        core.RecordProvenance(materializedFalse, branch);

        var merged = core.EmitSelect(compare, materializedTrue, materializedFalse);
        core.RecordProvenance(merged, branch);
        return merged;
    }

    public static Width MergedWidth(Width first, Width second)
    {
        if (first == Width.Single && second == Width.Single) return Width.Single;

        return first.IsFloatingPoint() || second.IsFloatingPoint()
            ? Width.Double
            : WidthInference.CombineWidth(first, second);
    }

    private static void StoreField(IStatementScope scope, InstructionExpression<CilInstruction> e,
        CilInstruction ins, object receiver, string dotted, int offset)
    {
        var (storeValue, _) = scope.Eval(e.Arguments[1]);
        var materialized = scope.Core.Decode(storeValue);
        scope.Note(materialized, ins);
        if (scope.RegionOf(receiver) is { } pointer)
            scope.Core.EmitStoreInd(pointer, materialized, offset);
        else
            scope.StructFields[(receiver, dotted)] = materialized;
    }

    private static void ZeroLeaves(IStatementScope scope, object receiver, StructShape shape, CilInstruction ins)
    {
        var pointer = scope.RegionOf(receiver);
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
        {
            var zero = scope.Core.EmitConst(Value.I64(0));
            scope.Note(zero, ins);
            if (pointer is { } cell)
                scope.Core.EmitStoreInd(cell, zero, leaf.Offset);
            else
                scope.StructFields[(receiver, leaf.Path)] = zero;
        }
    }
}
