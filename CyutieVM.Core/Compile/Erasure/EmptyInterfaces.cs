using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>
///     Drops the framework interfaces whose members erasure removed. The runtime cannot load a type that lacks one.
/// </summary>
internal static class EmptyInterfaces
{
    public static void Drop(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        {
            // These may leave a member to derived types.
            if (type.IsInterface || type.IsAbstract) continue;

            for (var at = type.Interfaces.Count - 1; at >= 0; at--)
                if (Lacks(module, type, type.Interfaces[at]))
                    type.Interfaces.RemoveAt(at);
        }
    }

    private static bool Lacks(ModuleDefinition module, TypeDefinition type, InterfaceImplementation implementation)
    {
        if (implementation.Interface is null or TypeDefinition) return false;

        implementation.Interface.Resolve(module.RuntimeContext, out var contract);
        if (contract is null) return false;

        var generics = GenericContext.FromType(implementation.Interface);
        foreach (var required in contract.Methods)
        {
            if (!required.IsAbstract || required.Signature is null) continue;

            var wanted = required.Signature.InstantiateGenericTypes(generics);
            if (type.Methods.Any(own => own.Name == required.Name && Fills(own.Signature, wanted))) continue;
            if (type.MethodImplementations.Any(impl => impl.Declaration?.Name == required.Name
                                                       && Fills(impl.Body?.Signature, wanted)))
                continue;
            if (Inherits(module, type, required.Name!, wanted)) continue;

            return true;
        }

        return false;
    }

    private static bool Inherits(ModuleDefinition module, TypeDefinition type, Utf8String name, MethodSignature wanted)
    {
        var above = type.BaseType?.ToTypeSignature(false);
        while (above is not null)
        {
            above.GetUnderlyingTypeDefOrRef()!.Resolve(module.RuntimeContext, out var declared);
            if (declared is null) return true;

            var generics = GenericContext.FromType(above);
            if (declared.Methods.Any(own => own.Name == name
                                            && Fills(own.Signature?.InstantiateGenericTypes(generics), wanted)))
                return true;

            above = declared.BaseType?.ToTypeSignature(false).InstantiateGenericTypes(generics);
        }

        return false;
    }

    // The scope is ignored because the framework refers to its own types through another library than the program does.
    private static bool Fills(MethodSignature? own, MethodSignature wanted)
    {
        return own is not null
               && own.ReturnType.FullName == wanted.ReturnType.FullName
               && own.ParameterTypes.Select(type => type.FullName)
                   .SequenceEqual(wanted.ParameterTypes.Select(type => type.FullName));
    }
}
