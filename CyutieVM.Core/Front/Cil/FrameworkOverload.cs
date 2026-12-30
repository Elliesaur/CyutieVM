using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Cil;

internal static class FrameworkOverload
{
    /// <summary>
    ///     Finds a non generic member with the callee's name, kind and return type that takes the given parameters.
    ///     Returns <c>null</c> if the type declares none.
    /// </summary>
    public static MemberReference? Find(
        ModuleDefinition module, MemberReference callee, MethodSignature signature, IReadOnlyList<TypeSignature> wanted)
    {
        if (callee.DeclaringType?.ToTypeDefOrRef()?.ResolveDefinition() is not { } owner) return null;

        var found = owner.Methods.FirstOrDefault(candidate =>
            candidate.Name == callee.Name
            && candidate.IsStatic == !signature.HasThis
            && candidate.GenericParameters.Count == 0
            && candidate.Signature is { } other
            && SignatureComparer.Default.Equals(other.ReturnType, signature.ReturnType)
            && other.ParameterTypes.SequenceEqual(wanted, SignatureComparer.Default));

        return found is null
            ? null
            : new MemberReference(callee.Parent, callee.Name, found.Signature!.ImportWith(module.DefaultImporter));
    }
}
