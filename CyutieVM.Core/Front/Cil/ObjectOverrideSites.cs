using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Finds calls of Object's virtual methods on program classes with the override each hierarchy declares.
/// </summary>
internal static class ObjectOverrideSites
{
    public static IReadOnlyDictionary<CilInstruction, MethodDefinition> Find(MethodDefinition? method)
    {
        var found = new Dictionary<CilInstruction, MethodDefinition>(ReferenceEqualityComparer.Instance);
        if (method?.CilMethodBody is not { } body) return found;

        StackProducers? stack = null;
        foreach (var call in body.Instructions)
        {
            if (call.OpCode.Code != CilCode.Callvirt || call.Operand is not IMethodDescriptor callee) continue;
            if (!IsObjectVirtual(callee)) continue;

            stack ??= LiftedBody.Of(body).Stack;
            var receiver = stack.Find(call, callee.Signature!.ParameterTypes.Count);
            if (DeclaredClass(receiver, method) is { } declared && Override(declared, callee) is { } over)
                found[call] = over;
        }

        return found;
    }

    public static TypeDefinition? DeclaredClass(CilInstruction? producer, MethodDefinition method)
    {
        return ClassOf(DeclaredType(producer, method));
    }

    public static bool IsRootedAtObject(TypeDefinition type)
    {
        return DispatchPlan.UserHierarchy(type)[0].BaseType?.IsTypeOf("System", "Object") == true;
    }

    private static bool IsObjectVirtual(IMethodDescriptor callee)
    {
        return callee is { Name.Value: "ToString" or "Equals" or "GetHashCode", Signature.HasThis: true }
               && callee.DeclaringType?.IsTypeOf("System", "Object") == true;
    }

    private static TypeSignature? DeclaredType(CilInstruction? producer, MethodDefinition method)
    {
        if (producer is null) return null;
        if (producer.IsLdloc()) return producer.GetLocalVariable(method.CilMethodBody!.LocalVariables).VariableType;
        if (producer.IsLdarg()) return producer.GetParameter(method.Parameters).ParameterType;

        return (producer.OpCode.Code, producer.Operand) switch
        {
            (CilCode.Newobj, IMethodDescriptor constructor) => SignatureOf(constructor.DeclaringType as ITypeDefOrRef),
            (CilCode.Call or CilCode.Callvirt, IMethodDescriptor called) => called.Signature?.ReturnType,
            (CilCode.Ldfld or CilCode.Ldsfld, IFieldDescriptor field) => field.Signature?.FieldType,
            (CilCode.Castclass or CilCode.Isinst, ITypeDefOrRef type) => SignatureOf(type),
            _ => null
        };
    }

    // The value type flag does not matter because only a class is wanted.
    private static TypeSignature? SignatureOf(ITypeDefOrRef? type)
    {
        return type is TypeSpecification { Signature: { } signature } ? signature : type?.ToTypeSignature(false);
    }

    private static TypeDefinition? ClassOf(TypeSignature? type)
    {
        return type is TypeDefOrRefSignature or GenericInstanceTypeSignature
               && OwnDefinitions.FindType(type) is { IsValueType: false, IsInterface: false } declared
            ? declared
            : null;
    }

    // The highest override introduces the slot. A hierarchy under a framework class other than Object may hold host
    // objects that program dispatch cannot reach.
    private static MethodDefinition? Override(TypeDefinition type, IMethodDescriptor objectMethod)
    {
        if (!IsRootedAtObject(type)) return null;

        foreach (var level in DispatchPlan.UserHierarchy(type))
        foreach (var method in level.Methods)
            if (method is { IsVirtual: true, IsNewSlot: false } && method.Name == objectMethod.Name
                                                                && SameParameters(method, objectMethod))
                return method;

        return null;
    }

    private static bool SameParameters(MethodDefinition method, IMethodDescriptor objectMethod)
    {
        return method.Signature is { } own && objectMethod.Signature is { } declared
                                           && own.ParameterTypes.SequenceEqual(declared.ParameterTypes,
                                               SignatureComparer.Default);
    }
}
