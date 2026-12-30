using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Metadata;

internal static class TypeHierarchy
{
    public static bool Inherits(TypeDefinition type, TypeDefinition declaring)
    {
        for (var current = type; current is not null; current = current.BaseType as TypeDefinition)
        {
            if (ReferenceEquals(current, declaring)) return true;

            foreach (var contract in current.Interfaces)
                if (ReferenceEquals(contract.Interface, declaring))
                    return true;
        }

        return false;
    }

    /// <summary>Returns every non-interface type of the interface's module that implements it.</summary>
    public static List<TypeDefinition> Implementers(TypeDefinition contract)
    {
        if (contract.DeclaringModule is not { } module) return [];

        return [.. module.GetAllTypes().Where(type => !type.IsInterface && Inherits(type, contract))];
    }

    /// <summary>Determines whether every value of a type is a reference to an object of the module.</summary>
    public static bool HoldsOnlyObjects(TypeDefinition type)
    {
        if (type.IsValueType || type.IsDelegate) return false;

        return !type.IsInterface || Implementers(type).All(implementer => !implementer.IsValueType);
    }
}
