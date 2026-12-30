using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Refers to the framework's unchecked reinterpretation of a reference as one type.</summary>
internal static class ReferenceAs
{
    /// <summary>Returns <c>Unsafe.As&lt;T&gt;(object)</c> for one type and imports it into a module.</summary>
    public static IMethodDescriptor Of(ModuleDefinition module, TypeSignature type)
    {
        var reinterprets = typeof(Unsafe).GetMethods()
            .Single(member => member.Name == nameof(Unsafe.As)
                              && member.GetGenericArguments().Length == 1
                              && member.GetParameters() is [{ ParameterType: var taken }]
                              && taken == typeof(object));

        return new MethodSpecification(
            (IMethodDefOrRef)module.DefaultImporter.ImportMethod(reinterprets),
            new GenericInstanceMethodSignature([module.DefaultImporter.ImportTypeSignature(type)]));
    }
}
