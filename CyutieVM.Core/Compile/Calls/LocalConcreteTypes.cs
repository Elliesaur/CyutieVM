using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Layout;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Finds the locals whose stores all agree on one concrete type.</summary>
internal static class LocalConcreteTypes
{
    public static IReadOnlyDictionary<int, int> Of(
        MethodDefinition method,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        CallResultType resultOf,
        Func<FieldDefinition, int?>? fieldOf = null)
    {
        return TypeFlow.Of(method, objectShapes, resultOf, fieldOf).Locals;
    }
}
