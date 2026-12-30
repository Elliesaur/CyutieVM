using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>Identifies the attribute rows the CLR reads and the ones still needed.</summary>
internal static class RuntimeReadAttributes
{
    public static IReadOnlySet<TypeDefinition> StillNeeded(ModuleDefinition module)
    {
        var carriers = new HashSet<TypeDefinition>();
        foreach (var type in module.GetAllTypes())
            if (HasRuntimeReadAttribute(type))
                carriers.Add(type);

        var needed = new HashSet<TypeDefinition>();
        if (carriers.Count == 0) return needed;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var local in body.LocalVariables)
                Note(local.VariableType, carriers, needed);

            foreach (var instruction in body.Instructions)
                switch (instruction.Operand)
                {
                    case ITypeDefOrRef named:
                        Note(named, carriers, needed);
                        break;
                    case IFieldDescriptor field:
                        Note(field.DeclaringType, carriers, needed);
                        Note(field.Signature?.FieldType, carriers, needed);
                        break;
                    case MethodSpecification { Signature: { } instantiation } specification:
                        Note(specification.DeclaringType, carriers, needed);
                        foreach (var argument in instantiation.TypeArguments)
                            Note(argument, carriers, needed);
                        break;
                    case IMethodDescriptor callee:
                        Note(callee.DeclaringType, carriers, needed);
                        break;
                }
        }

        return needed;
    }

    public static void ClearExceptRuntimeRead(TypeDefinition type, IReadOnlySet<TypeDefinition> needed)
    {
        if (!needed.Contains(type))
        {
            type.CustomAttributes.Clear();
            return;
        }

        for (var i = type.CustomAttributes.Count - 1; i >= 0; i--)
            if (!IsRuntimeRead(type.CustomAttributes[i]))
                type.CustomAttributes.RemoveAt(i);
    }

    /// <summary>Clears a field's attribute rows except the one that makes a static per thread.</summary>
    public static void ClearField(FieldDefinition field)
    {
        for (var i = field.CustomAttributes.Count - 1; i >= 0; i--)
            if (!FrameworkTypes.IsThreadStaticAttribute(field.CustomAttributes[i]))
                field.CustomAttributes.RemoveAt(i);
    }

    /// <summary>Clears a method's attribute rows except the one that makes it an accessor the CLR implements.</summary>
    public static void ClearMethod(MethodDefinition method)
    {
        for (var i = method.CustomAttributes.Count - 1; i >= 0; i--)
            if (method.CustomAttributes[i].Constructor?.DeclaringType?.IsTypeOf(
                    "System.Runtime.CompilerServices", "UnsafeAccessorAttribute") != true)
                method.CustomAttributes.RemoveAt(i);
    }

    private static bool HasRuntimeReadAttribute(TypeDefinition type)
    {
        foreach (var attribute in type.CustomAttributes)
            if (IsRuntimeRead(attribute))
                return true;

        return false;
    }

    // The runtime lays out inline arrays and formats flags enums from these.
    private static bool IsRuntimeRead(CustomAttribute attribute)
    {
        return attribute.Constructor?.DeclaringType is { } type
               && (type.IsTypeOf("System.Runtime.CompilerServices", "InlineArrayAttribute")
                   || type.IsTypeOf("System", "FlagsAttribute"));
    }

    private static void Note(ITypeDescriptor? named, HashSet<TypeDefinition> carriers,
        HashSet<TypeDefinition> needed)
    {
        switch (named)
        {
            case TypeDefinition definition when carriers.Contains(definition):
                needed.Add(definition);
                break;
            case TypeSpecification { Signature: { } signature }:
                Note(signature, carriers, needed);
                break;
        }
    }

    private static void Note(TypeSignature? signature, HashSet<TypeDefinition> carriers,
        HashSet<TypeDefinition> needed)
    {
        if (OwnDefinitions.FindType(signature) is { } definition
            && carriers.Contains(definition))
            needed.Add(definition);
    }
}
