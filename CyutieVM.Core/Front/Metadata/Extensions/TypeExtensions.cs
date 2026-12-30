using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Metadata.Extensions;

internal static class TypeExtensions
{
    /// <summary>Returns a named type's definition or null. Arrays, pointers and byrefs always give null.</summary>
    public static TypeDefinition? ResolveDefinition(this ITypeDefOrRef type)
    {
        // AsmResolver would resolve such a specification to its element type.
        if (type is TypeSpecification { Signature: not (TypeDefOrRefSignature or GenericInstanceTypeSignature) })
            return null;

        // Types outside the module only resolve with its runtime context.
        return type.TryResolve(type.ContextModule?.RuntimeContext, out var definition) ? definition : null;
    }

    /// <summary>Determines whether a type resolves to a class, an interface or a delegate.</summary>
    public static bool IsClass(this ITypeDefOrRef type)
    {
        return type.ResolveDefinition() is { IsValueType: false };
    }

    public static bool IsEnum(this ITypeDefOrRef type)
    {
        return type.ResolveDefinition() is { IsEnum: true };
    }

    public static bool IsEnum(this TypeSignature type)
    {
        return type is TypeDefOrRefSignature { Type: { } named } && named.IsEnum();
    }

    public static bool IsRefStruct(this TypeSignature type)
    {
        return type is TypeDefOrRefSignature or GenericInstanceTypeSignature
               && type.GetUnderlyingTypeDefOrRef()?.ResolveDefinition() is { IsByRefLike: true };
    }

    public static bool IsSpan(this TypeSignature? type)
    {
        return type is GenericInstanceTypeSignature { TypeArguments.Count: 1 } span
               && span.GenericType.IsTypeOf("System", "Span`1");
    }

    /// <summary>Determines whether a type is void under any modifiers.</summary>
    public static bool IsVoid(this TypeSignature? type)
    {
        while (type is CustomModifierTypeSignature modified) type = modified.BaseType;

        return type?.ElementType == ElementType.Void;
    }

    public static bool NamesGenericParameter(this TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(NamesGenericParameter),
            TypeSpecificationSignature wrapper => wrapper.BaseType.NamesGenericParameter(),
            _ => false
        };
    }

    public static bool IsReadOnlySpan(this TypeSignature? type)
    {
        return type is GenericInstanceTypeSignature { TypeArguments.Count: 1 } span
               && span.GenericType.IsTypeOf("System", "ReadOnlySpan`1");
    }

    public static TypeSignature? EnumUnderlyingType(this ITypeDefOrRef type)
    {
        return type.ResolveDefinition() is { IsEnum: true } definition ? definition.GetEnumUnderlyingType() : null;
    }

    /// <summary>
    ///     Returns a type's signature with the value type flag set from its definition. Returns null when the type does
    ///     not resolve.
    /// </summary>
    public static TypeSignature? ToResolvedSignature(this ITypeDefOrRef type)
    {
        if (type is TypeSpecification { Signature: { } specified }) return specified;

        return type.ResolveDefinition() is { } definition ? type.ToTypeSignature(definition.IsValueType) : null;
    }
}
