using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;
using Echo.Ast;

namespace CyutieVM.Core.Front.Memory;

/// <summary>
///     Selects the locals of another assembly's value types that are used only as the receiver of their members. The
///     host owns them.
/// </summary>
internal static class HostValueLocals
{
    public static IReadOnlyList<CilLocalVariable> Of(IEnumerable<Block> blocks)
    {
        List<AstNode<CilInstruction>> nodes =
        [
            .. blocks.SelectMany(block => block.Statements).SelectMany(statement => statement.GetAllNodes())
        ];

        // Receiver addresses are gathered first because each node is also visited on its own.
        HashSet<CilInstruction> receivers = [];
        HashSet<CilLocalVariable> candidates = [];
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> call) continue;
            if (call.Instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
            if (call.Arguments.Count == 0) continue;
            if (call.Arguments[0] is not InstructionExpression<CilInstruction> address) continue;
            if (ReceiverLocalOf(call.Arguments[0]) is not { } receiver) continue;
            if (!IsHostReceiverCall(call.Instruction.Operand as IMethodDescriptor, receiver)) continue;

            receivers.Add(address.Instruction);
            candidates.Add(receiver);
        }

        // An awaiter's address is also a ref T argument of AwaitUnsafeOnCompleted.
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> call) continue;
            if (call.Instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
            if (call.Instruction.Operand is not IMethodDescriptor callee) continue;
            if (callee.Signature is not { } signature) continue;

            // A generic method declares placeholders such as `ref !!0` where the call site says `ref TaskAwaiter<int>`.
            var instantiation = (callee as MethodSpecification)?.Signature;
            var offset = signature.HasThis ? 1 : 0;

            for (var i = offset; i < call.Arguments.Count; i++)
            {
                var declared = i - offset;
                if (declared >= signature.ParameterTypes.Count) break;

                var parameter = signature.ParameterTypes[declared];
                if (instantiation is { } arguments) parameter = parameter.InstantiateGenericTypes(new GenericContext(null, arguments));
                if (parameter is not ByReferenceTypeSignature byRef) continue;
                if (call.Arguments[i] is not InstructionExpression<CilInstruction> argument) continue;
                if (ReceiverLocalOf(call.Arguments[i]) is not { } passed) continue;
                if (!Same(QualifyingType(passed), byRef.BaseType)) continue;

                receivers.Add(argument.Instruction);
                candidates.Add(passed);
            }
        }

        // A host local is one cell with a handle. initobj writes the null handle to it.
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> blank) continue;
            if (blank.Instruction.OpCode.Code != CilCode.Initobj) continue;
            if (blank.Arguments.Count == 0) continue;
            if (blank.Instruction.Operand is not ITypeDefOrRef written) continue;
            if (blank.Arguments[0] is not InstructionExpression<CilInstruction> address) continue;
            if (ReceiverLocalOf(blank.Arguments[0]) is not { } local) continue;
            if (!Same(QualifyingType(local), written)) continue;

            receivers.Add(address.Instruction);
            candidates.Add(local);
        }

        // A read into a field of the value's type moves only the handle. These reads must be gathered before the
        // refusal below.
        HashSet<CilInstruction> moves = [];
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> store) continue;
            if (store.Instruction.OpCode.Code is not (CilCode.Stfld or CilCode.Stsfld)) continue;
            if (store.Arguments.Count == 0) continue;
            if (store.Instruction.Operand is not IFieldDescriptor field) continue;
            if (field.Signature?.FieldType is not { } stored) continue;
            if (store.Arguments[^1] is not InstructionExpression<CilInstruction> value) continue;
            if (value.Instruction.Operand is not CilLocalVariable moved) continue;
            if (!value.Instruction.IsLdloc()) continue;
            if (!Same(QualifyingType(moved), stored)) continue;

            moves.Add(value.Instruction);
        }

        // A box of the value's type takes the handle and copies the value.
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> box || box.Instruction.OpCode.Code != CilCode.Box)
                continue;
            if (box.Arguments is not [InstructionExpression<CilInstruction> value]) continue;
            if (!value.Instruction.IsLdloc() || value.Instruction.Operand is not CilLocalVariable boxed) continue;
            if (box.Instruction.Operand is not ITypeDefOrRef type || !Same(QualifyingType(boxed), type)) continue;

            moves.Add(value.Instruction);
        }

        // A return needs no type check because a mismatched body would not verify.
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> consumer) continue;

            if (consumer.Instruction.OpCode.Code == CilCode.Ret)
            {
                if (consumer.Arguments.Count != 1) continue;
                if (consumer.Arguments[0] is not InstructionExpression<CilInstruction> returned) continue;
                if (returned.Instruction.Operand is not CilLocalVariable given) continue;
                if (!returned.Instruction.IsLdloc()) continue;
                if (QualifyingType(given) is null) continue;

                moves.Add(returned.Instruction);

                continue;
            }

            if (consumer.Instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
            if (consumer.Instruction.Operand is not IMethodDescriptor called) continue;
            if (called.Signature is not { } signature) continue;

            var instance = (called as MethodSpecification)?.Signature;
            var first = signature.HasThis ? 1 : 0;
            for (var i = first; i < consumer.Arguments.Count; i++)
            {
                var declared = i - first;
                if (declared >= signature.ParameterTypes.Count) break;

                var parameter = signature.ParameterTypes[declared];
                if (instance is { } arguments) parameter = parameter.InstantiateGenericTypes(new GenericContext(null, arguments));
                if (consumer.Arguments[i] is not InstructionExpression<CilInstruction> passedValue) continue;
                if (passedValue.Instruction.Operand is not CilLocalVariable passed) continue;
                if (!passedValue.Instruction.IsLdloc()) continue;
                if (!Same(QualifyingType(passed), parameter)) continue;

                moves.Add(passedValue.Instruction);
            }
        }

        HashSet<CilLocalVariable> refused = [];
        foreach (var node in nodes)
        {
            if (node is not InstructionExpression<CilInstruction> expression) continue;
            if (expression.Instruction.Operand is not CilLocalVariable mentioned) continue;
            if (QualifyingType(mentioned) is null) continue;
            if (receivers.Contains(expression.Instruction)) continue;
            if (moves.Contains(expression.Instruction)) continue;
            if (expression.Instruction.IsStloc()) continue;

            refused.Add(mentioned);
        }

        return [.. candidates.Where(local => !refused.Contains(local)).OrderBy(local => local.Index)];
    }

    /// <summary>
    ///     Determines whether a slot holds an immutable framework value such as a <c>decimal</c> or a <c>DateTime</c>.
    /// </summary>
    // Nothing writes the box behind the handle. A reference to the value can be the address of the cell with the
    // handle.
    public static bool IsImmutableHostValue(TypeSignature type)
    {
        return IsHostSlotType(type)
               && type.ToTypeDefOrRef().ResolveDefinition() is { } definition
               && definition.HasCustomAttribute("System.Runtime.CompilerServices", "IsReadOnlyAttribute");
    }

    public static bool IsHostReceiverCall(IMethodDescriptor? callee, CilLocalVariable local)
    {
        if (callee?.DeclaringType is not { } declaring) return false;

        return Same(QualifyingType(local), declaring);
    }

    public static bool IsOwnTypeReceiver(IMethodDescriptor? callee, TypeSignature? slot)
    {
        if (callee?.DeclaringType is not { } declaring) return false;
        if (slot is not { IsValueType: true } value) return false;
        if (StructFieldAccess.StructTypeOf(slot) is not null) return false;

        return SignatureComparer.Default.Equals(value, declaring);
    }

    /// <summary>Determines whether a slot of this type is one cell with a handle the host owns.</summary>
    public static bool IsHostSlotType(TypeSignature type)
    {
        var declared = type switch
        {
            TypeDefOrRefSignature { IsValueType: true } named => named.Type,
            GenericInstanceTypeSignature { IsValueType: true } constructed => constructed.GenericType,
            _ => null
        };

        if (declared is null or TypeDefinition) return false;

        return StructFieldAccess.StructTypeOf(type) is null;
    }

    /// <summary>Determines whether a type operand is a framework value type the host keeps in a box.</summary>
    public static bool IsHostValue(object? operand)
    {
        if (operand is not ITypeDefOrRef type) return false;

        return type.ResolveDefinition() is { IsValueType: true, IsEnum: false, IsByRefLike: false }
               && IsHostSlotType(type.ToTypeSignature(true));
    }

    private static TypeSignature? QualifyingType(CilLocalVariable local)
    {
        var declared = local.VariableType switch
        {
            TypeDefOrRefSignature { IsValueType: true } named => named.Type,
            GenericInstanceTypeSignature { IsValueType: true } constructed => constructed.GenericType,
            _ => null
        };

        if (declared is null or TypeDefinition) return null;
        if (CorLibScalars.Of(local.VariableType) is not null) return null;
        if (StructFieldAccess.StructTypeOf(local.VariableType) is not null) return null;

        return local.VariableType;
    }

    private static bool Same(TypeSignature? held, ITypeDescriptor other)
    {
        return held is not null && SignatureComparer.Default.Equals(held, other);
    }

    public static TypeSignature? ReceiverSlotType(Expression<CilInstruction> expression)
    {
        if (expression is not InstructionExpression<CilInstruction> address) return null;

        // A reference parameter to an immutable value is the address of the caller's cell.
        if (address.Instruction.IsLdarg())
        {
            return address.Instruction.Operand is Parameter
                   {
                       ParameterType: ByReferenceTypeSignature { BaseType: var held }
                   } && IsImmutableHostValue(held)
                ? held
                : null;
        }

        return address.Instruction.OpCode.Code switch
        {
            CilCode.Ldloca or CilCode.Ldloca_S =>
                (address.Instruction.Operand as CilLocalVariable)?.VariableType,
            CilCode.Ldarga or CilCode.Ldarga_S =>
                (address.Instruction.Operand as Parameter)?.ParameterType,
            CilCode.Ldflda or CilCode.Ldsflda =>
                (address.Instruction.Operand as IFieldDescriptor)?.Signature?.FieldType,
            CilCode.Ldelema => (address.Instruction.Operand as ITypeDefOrRef)?.ToResolvedSignature(),
            _ => null
        };
    }

    private static CilLocalVariable? ReceiverLocalOf(Expression<CilInstruction> expression)
    {
        return expression is InstructionExpression<CilInstruction> address
               && address.Instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S
               && address.Instruction.Operand is CilLocalVariable local
            ? local
            : null;
    }
}
