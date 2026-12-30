using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Compile.Layout;

// A type initializer runs without being called. It has to be kept only when it has an observable effect.
internal sealed partial class StaticLayout
{
    private static bool IsRunnableInitializer(TypeDefinition type, MethodDefinition cctor)
    {
        if (type.GenericParameters.Count > 0)
            return false;
        if (cctor.CilMethodBody is not { } body)
            return false;

        foreach (var ins in body.Instructions)
            if (IsFieldAccess(ins.OpCode.Code) && ins.Operand is not FieldDefinition)
                return false;

        return true;
    }

    private static string GetNotRunReason(
        TypeDefinition type, MethodDefinition cctor, IReadOnlySet<MethodDefinition>? refusedInitializers)
    {
        if (refusedInitializers?.Contains(cctor) == true)
            return "it reaches a method the compile cannot virtualize";
        if (type.GenericParameters.Count > 0)
            return "its type is generic";
        if (cctor.CilMethodBody is null)
            return "it has no body";

        return "it names a field another module declares";
    }

    private static bool IsAttributableArrayLiteralInit(IList<CilInstruction> instructions, int index)
    {
        return RvaFieldInit.IsArrayLiteralInitShape(instructions, index, out _, out _, out _)
               && index + 1 < instructions.Count
               && instructions[index + 1].OpCode.Code == CilCode.Stsfld
               && instructions[index + 1].Operand is FieldDefinition { IsStatic: true };
    }

    private static bool NamesNoModuleType(IMethodDescriptor target, bool constructsItsReceiver)
    {
        // The type arguments of a generic method are only on its specification.
        if (target is MethodSpecification specification)
            return specification is { Signature: { } arguments, Method: { } instantiated }
                   && !arguments.TypeArguments.Any(NamesModuleType)
                   && NamesNoModuleType(instantiated, constructsItsReceiver);

        if (target.DeclaringType is not { } declaringType || NamesModuleType(declaringType))
            return false;

        if (target.Signature is not { } signature)
            return false;

        // No member of Unsafe calls a virtual member of what it receives.
        if (declaringType.IsTypeOf("System.Runtime.CompilerServices", "Unsafe")) return true;

        // Copying a run of image data into an array calls nothing of the module. A framework fault's constructor stores
        // what it receives without calling a member of it.
        if (declaringType.IsTypeOf("System.Runtime.CompilerServices", "RuntimeHelpers")
            && target.Name?.Value == "InitializeArray")
            return true;

        if (constructsItsReceiver
            && declaringType.FullName is { } faulted
            && faulted.StartsWith("System.", StringComparison.Ordinal)
            && faulted.EndsWith("Exception", StringComparison.Ordinal))
            return true;

        if (signature.HasThis && !constructsItsReceiver && !IsInertType(declaringType))
            return false;

        if (!IsInertType(signature.ReturnType))
            return false;

        foreach (var parameter in signature.ParameterTypes.Concat(signature.SentinelParameterTypes))
            if (!IsInertType(parameter))
                return false;

        return true;
    }

    private static bool NamesModuleType(ITypeDescriptor? type)
    {
        return type switch
        {
            // A TypeReference scoped to the module is a type defined here (ECMA-335 II.22.38). It must be matched
            // before the next case.
            TypeReference { Scope: ModuleDefinition or null } => true,
            TypeReference => false,
            CorLibTypeSignature => false,
            // A generic parameter counts because anything can be substituted for it.
            TypeDefinition => true,
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic =>
                NamesModuleType(generic.GenericType) || generic.TypeArguments.Any(NamesModuleType),
            TypeDefOrRefSignature { Type: { } inner } => NamesModuleType(inner),
            TypeSpecificationSignature { BaseType: { } inner } => NamesModuleType(inner),
            TypeSpecification { Signature: { } inner } => NamesModuleType(inner),
            FunctionPointerTypeSignature { Signature: { } pointee } =>
                NamesModuleType(pointee.ReturnType)
                || pointee.ParameterTypes.Any(NamesModuleType)
                || pointee.SentinelParameterTypes.Any(NamesModuleType),
            _ => true
        };
    }

    private static bool HasStartupEffect(MethodDefinition cctor, HashSet<FieldDefinition> covered)
    {
        if (cctor.CilMethodBody is not { } body)
            return false;

        foreach (var ins in body.Instructions)
            switch (ins.OpCode.Code)
            {
                case CilCode.Call or CilCode.Callvirt or CilCode.Calli or CilCode.Newobj
                    or CilCode.Ldftn or CilCode.Ldvirtftn
                    or CilCode.Throw or CilCode.Rethrow:
                    return true;
                case CilCode.Stsfld or CilCode.Stfld or CilCode.Ldsflda or CilCode.Ldflda
                    when ins.Operand is FieldDefinition target && covered.Contains(target):
                    return true;
            }

        return false;
    }
}
