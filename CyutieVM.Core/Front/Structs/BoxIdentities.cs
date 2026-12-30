using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;

namespace CyutieVM.Core.Front.Structs;

/// <summary>
///     Names the identity a boxed value of each value type is keyed on. Each instantiation of a generic one gets its
///     own.
/// </summary>
internal sealed class BoxIdentities
{
    private const int FirstInstantiated = -0x40000000;

    private static readonly ConditionalWeakTable<ModuleDefinition, BoxIdentities> Modules = new();

    private readonly Dictionary<string, int> _instantiated;

    private BoxIdentities(Dictionary<string, int> instantiated)
    {
        _instantiated = instantiated;
    }

    /// <summary>
    ///     Returns <c>null</c> if the module never boxes a type and otherwise the identity its box is keyed on.
    /// </summary>
    public static int? Of(ITypeDescriptor? type)
    {
        switch (type)
        {
            case TypeDefinition { IsValueType: true, IsEnum: false } declared:
                return StructFieldAccess.BoxTypeId(declared);

            case TypeSpecification { Signature: { } signature }:
                return Of(signature);

            case TypeSignature signature:
                return Of(signature);

            default:
                return null;
        }
    }

    /// <summary>Counts the value and reference instantiations a module reaches.</summary>
    public static int Instantiations(ModuleDefinition module)
    {
        return Closure(module).Count;
    }

    private static int? Of(TypeSignature signature)
    {
        if (StructFieldAccess.StructTypeOf(signature) is { } declared) return StructFieldAccess.BoxTypeId(declared);

        if (signature is not GenericInstanceTypeSignature { GenericType: TypeDefinition { IsValueType: true } open })
            return null;

        if (open.DeclaringModule is not { } module) return null;

        return Modules.GetValue(module, Numbered)._instantiated.TryGetValue(signature.FullName, out var numbered)
            ? numbered
            : null;
    }

    private static BoxIdentities Numbered(ModuleDefinition module)
    {
        var names = Closure(module)
            .Select(one => one.Def is TypeDefinition { IsValueType: true } open
                ? new GenericInstanceTypeSignature(open, true, [.. one.TypeArgs]).FullName
                : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Dictionary<string, int> instantiated = new(StringComparer.Ordinal);
        for (var at = 0; at < names.Count; at++) instantiated[names[at]] = FirstInstantiated - at;

        return new BoxIdentities(instantiated);
    }

    private static IReadOnlyList<Instantiation> Closure(ModuleDefinition module)
    {
        return GenericInstantiationClosure.Discover(
            module.GetAllTypes()
                .Where(type => !ToolchainTypes.IsToolchainOwn(type))
                .SelectMany(type => type.Methods)
                .Where(method => method.CilMethodBody is not null));
    }
}
