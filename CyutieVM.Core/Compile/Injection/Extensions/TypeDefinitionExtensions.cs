using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Injection.Extensions;

/// <summary>Walks a set of type definitions and the types nested inside them.</summary>
internal static class TypeDefinitionExtensions
{
    public static IEnumerable<TypeDefinition> SelfAndNested(this IEnumerable<TypeDefinition> roots)
    {
        return Walk(roots);
    }

    private static IEnumerable<TypeDefinition> Walk(IEnumerable<TypeDefinition> roots)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var nested in Walk(root.NestedTypes))
                yield return nested;
        }
    }

    public static IReadOnlyList<MethodDefinition> Methods(this IEnumerable<TypeDefinition> roots)
    {
        List<MethodDefinition> methods = [];
        foreach (var type in roots.SelfAndNested()) methods.AddRange(type.Methods);

        return methods;
    }

    public static IReadOnlyList<MethodDefinition> Bodies(this IEnumerable<TypeDefinition> roots)
    {
        return [.. roots.Methods().Where(method => method.CilMethodBody is { Instructions.Count: > 0 })];
    }
}
