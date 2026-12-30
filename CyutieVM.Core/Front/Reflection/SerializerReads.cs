using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>
///     Decides whether a call passes a serializer a program object that it would read as empty by reflection.
/// </summary>
internal static class SerializerReads
{
    private const string JsonMetadata = "System.Text.Json.Serialization.Metadata";

    private const string JsonSerialization = "System.Text.Json.Serialization";

    private static readonly string[] SerializerNamespaces =
    [
        "System.Text.Json", "System.Xml.Serialization", "System.Runtime.Serialization", "Newtonsoft.Json"
    ];

    // The source generator's description types. Members of one record a type only to refer to what it describes.
    private static readonly string[] JsonDescriptions =
    [
        "JsonMetadataServices", "JsonParameterInfoValues", "JsonPropertyInfoValues`1", "JsonObjectInfoValues`1",
        "JsonCollectionInfoValues`1"
    ];

    public static string? Refusal(IMethodDescriptor callee, MethodDefinition? caller)
    {
        if (callee.DeclaringType is not { } declaring || !IsSerializer(declaring)) return null;
        if (caller is not null && IsGeneratedContext(caller)) return null;
        if (Instantiated(callee) is not { } signature) return null;

        var instance = (callee as MethodSpecification)?.Signature;
        if (ReadsThroughDescription(declaring, signature) || !MayNameOwnClass(instance, signature)) return null;

        return $"{declaring.FullName}::{callee.Name} reads the members of what it is given by reflection. An object of "
               + "a class this program declares keeps its members inside the engine and the host would read none.";
    }

    // The context's options resolve every type through the generated description.
    private static bool IsGeneratedContext(MethodDefinition caller)
    {
        for (var type = caller.DeclaringType; type is not null; type = type.DeclaringType)
            if (DerivesFromContext(type))
                return true;

        return false;
    }

    private static bool DerivesFromContext(TypeDefinition type)
    {
        var level = type.BaseType?.ResolveDefinition();
        while (level is not null && !level.IsTypeOf(JsonSerialization, "JsonSerializerContext"))
            level = level.BaseType?.ResolveDefinition();

        return level is not null;
    }

    private static bool IsSerializer(ITypeDescriptor declaring)
    {
        return declaring.Namespace?.ToString() is { } space
               && SerializerNamespaces.Any(serializer =>
                   space == serializer || space.StartsWith(serializer + ".", StringComparison.Ordinal));
    }

    private static MethodSignature? Instantiated(IMethodDescriptor callee)
    {
        if (callee.Signature is not { } signature) return null;

        var owner = callee.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic
            : null;

        return signature.InstantiateGenericTypes(
            new GenericContext(owner, (callee as MethodSpecification)?.Signature));
    }

    // A generated description member or one passed a description reads nothing by reflection.
    private static bool ReadsThroughDescription(ITypeDescriptor declaring, MethodSignature signature)
    {
        var open = declaring is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic.GenericType
            : declaring;

        return JsonDescriptions.Any(name => open.IsTypeOf(JsonMetadata, name))
               || signature.ParameterTypes.Any(IsJsonDescription);
    }

    private static bool IsJsonDescription(TypeSignature parameter)
    {
        return parameter.GetUnderlyingTypeDefOrRef() is { } named
               && (named.IsTypeOf(JsonMetadata, "JsonTypeInfo") || named.IsTypeOf(JsonMetadata, "JsonTypeInfo`1")
                   || named.IsTypeOf(JsonSerialization, "JsonSerializerContext"));
    }

    // A parameter typed object or Type may receive a program value that the signature cannot show.
    private static bool MayNameOwnClass(GenericInstanceMethodSignature? instance, MethodSignature signature)
    {
        return (instance?.TypeArguments.Any(NamesOwnClass) ?? false)
               || signature.ParameterTypes.Any(parameter => NamesOwnClass(parameter)
                                                            || parameter.ElementType is ElementType.Object
                                                            || parameter.IsTypeOf("System", "Type"));
    }

    private static bool NamesOwnClass(TypeSignature type)
    {
        return type switch
        {
            TypeDefOrRefSignature { Type: TypeDefinition { IsEnum: false } } => true,
            GenericInstanceTypeSignature generic => generic.GenericType is TypeDefinition
                                                    || generic.TypeArguments.Any(NamesOwnClass),
            TypeSpecificationSignature wrapper => NamesOwnClass(wrapper.BaseType),
            _ => false
        };
    }
}
