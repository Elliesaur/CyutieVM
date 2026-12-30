using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Refers to the framework exceptions the engine makes and tells apart.</summary>
internal static class HostFaults
{
    /// <summary>
    ///     Returns a reference to the core library type with this full name or <c>null</c> if there is none.
    /// </summary>
    public static TypeReference? TypeOf(ModuleDefinition module, string thrown)
    {
        var dot = thrown.LastIndexOf('.');
        var named = new TypeReference(module, module.CorLibTypeFactory.CorLibScope, thrown[..dot], thrown[(dot + 1)..]);

        return named.ResolveDefinition() is null ? null : named;
    }

    /// <summary>Returns the parameterless constructor of the core library exception with this full name.</summary>
    public static IMethodDescriptor ConstructorOf(ModuleDefinition module, string thrown)
    {
        var named = TypeOf(module, thrown) ?? throw new EmissionException($"The host has no type called '{thrown}'.");
        if (!named.ResolveDefinition()!.Methods.Any(method => method is
            {
                IsConstructor: true, IsStatic: false, Parameters.Count: 0
            }))
            throw new EmissionException($"The host's '{thrown}' is made by no empty constructor.");

        return named.CreateMemberReference(".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
    }
}
