using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

/// <summary>
///     Finds the generic classes of a module whose members contain a generic struct built from their own parameters.
/// </summary>
internal static class StructHolders
{
    /// <summary>Returns the candidate classes that contain such a struct directly or through another holder.</summary>
    public static HashSet<TypeDefinition> Find(ModuleDefinition module, Func<TypeDefinition, bool> candidate)
    {
        HashSet<TypeDefinition> holders = new(ReferenceEqualityComparer.Instance);
        bool grew;
        do
        {
            grew = false;
            foreach (var type in module.GetAllTypes())
                if (!holders.Contains(type) && candidate(type) && IsHolder(type, module, holders) && holders.Add(type))
                    grew = true;
        } while (grew);

        return holders;
    }

    private static bool IsHolder(TypeDefinition type, ModuleDefinition module, HashSet<TypeDefinition> holders)
    {
        if (type.Fields.Any(field => field.Signature is { } signature && Mentions(signature.FieldType, module, holders)))
            return true;

        foreach (var method in type.Methods)
        {
            if (method.Signature is { } signature && Mentions(signature, module, holders)) return true;

            if (method.CilMethodBody is not { } body) continue;

            if (body.LocalVariables.Any(local => Mentions(local.VariableType, module, holders))) return true;

            if (body.Instructions.Any(instruction => Mentions(instruction.Operand, module, holders))) return true;
        }

        return false;
    }

    private static bool Mentions(object? operand, ModuleDefinition module, HashSet<TypeDefinition> holders)
    {
        switch (operand)
        {
            case TypeSpecification { Signature: { } signature }:
                return Mentions(signature, module, holders);

            case MemberReference reference:
                return (reference.DeclaringType is TypeSpecification { Signature: { } declared }
                        && Mentions(declared, module, holders))
                       || reference.Signature switch
                       {
                           MethodSignature method => Mentions(method, module, holders),
                           FieldSignature field => Mentions(field.FieldType, module, holders),
                           _ => false
                       };

            case MethodSpecification specification:
                return Mentions(specification.Method, module, holders)
                       || (specification.Signature?.TypeArguments.Any(argument => Mentions(argument, module, holders))
                           ?? false);

            default:
                return false;
        }
    }

    private static bool Mentions(MethodSignature signature, ModuleDefinition module, HashSet<TypeDefinition> holders)
    {
        return Mentions(signature.ReturnType, module, holders)
               || signature.ParameterTypes.Any(parameter => Mentions(parameter, module, holders));
    }

    private static bool Mentions(TypeSignature? signature, ModuleDefinition module, HashSet<TypeDefinition> holders)
    {
        switch (signature)
        {
            case GenericInstanceTypeSignature generic:
                return (generic.GenericType is TypeDefinition definition
                        && ReferenceEquals(definition.DeclaringModule, module)
                        && (definition.IsValueType || holders.Contains(definition))
                        && generic.TypeArguments.Any(UsesParameter))
                       || generic.TypeArguments.Any(argument => Mentions(argument, module, holders));

            case TypeSpecificationSignature wrapper:
                return Mentions(wrapper.BaseType, module, holders);

            default:
                return false;
        }
    }

    private static bool UsesParameter(TypeSignature signature)
    {
        return signature switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(UsesParameter),
            TypeSpecificationSignature wrapper => UsesParameter(wrapper.BaseType),
            _ => false
        };
    }
}
