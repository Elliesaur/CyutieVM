using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Layout;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Determines which body fills a framework interface contract for a proven receiver.</summary>
internal static class InterfaceImplementations
{
    public static Func<int, IMethodDescriptor, int?> For(
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        Func<IMethodDescriptor, int?>? indexOf)
    {
        Dictionary<int, TypeDefinition> byTypeId = [];
        foreach (var (type, shape) in objectShapes) byTypeId[shape.TypeId] = type;

        return (typeId, contract) =>
        {
            if (indexOf is null) return null;
            if (!byTypeId.TryGetValue(typeId, out var type)) return null;
            if (Fills(type, contract) is not { } body) return null;

            return indexOf(body);
        };
    }

    public static Func<int, IMethodDescriptor, MethodDefinition?> BodyFor(
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        Dictionary<int, TypeDefinition> byTypeId = [];
        foreach (var (type, shape) in objectShapes) byTypeId[shape.TypeId] = type;

        return (typeId, contract) =>
            byTypeId.TryGetValue(typeId, out var type) ? Fills(type, contract) : null;
    }

    private static MethodDefinition? Fills(TypeDefinition type, IMethodDescriptor contract)
    {
        var wanted = contract.Name?.ToString();
        var declaring = contract.DeclaringType;
        if (wanted is null || declaring is null) return null;

        // A base outside this module has no implementation this compile could call.
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
        foreach (var implementation in level.MethodImplementations)
        {
            if (implementation.Declaration is not { } declared) continue;
            if (declared.Name?.ToString() != wanted) continue;
            if (!SignatureComparer.Default.Equals(declared.DeclaringType, declaring)) continue;
            if (implementation.Body is not MethodDefinition body) continue;
            if (body.CilMethodBody is null) continue;

            return body;
        }

        return null;
    }
}
