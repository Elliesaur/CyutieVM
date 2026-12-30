using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Metadata;

/// <summary>Decides whether one instantiation of a generic type can be used where another is declared.</summary>
internal static class Variance
{
    /// <summary>
    ///     Determines whether each argument of one instantiation is identical, open or convertible by variance to the
    ///     other's.
    /// </summary>
    public static bool MayStandFor(GenericInstanceTypeSignature implemented, GenericInstanceTypeSignature wanted)
    {
        if (implemented.GenericType.FullName != wanted.GenericType.FullName
            || implemented.TypeArguments.Count != wanted.TypeArguments.Count)
            return false;

        var parameters = implemented.GenericType.ResolveDefinition()?.GenericParameters;
        for (var at = 0; at < wanted.TypeArguments.Count; at++)
        {
            var have = implemented.TypeArguments[at];
            var want = wanted.TypeArguments[at];
            if (IsSame(have, want) || have.NamesGenericParameter()) continue;

            var variance = parameters is not null && at < parameters.Count
                ? parameters[at].Attributes & GenericParameterAttributes.VarianceMask
                : GenericParameterAttributes.NonVariant;
            if (variance == GenericParameterAttributes.NonVariant || have.IsValueType || want.IsValueType) return false;

            var converts = variance == GenericParameterAttributes.Covariant
                ? MayConvert(have, want)
                : MayConvert(want, have);
            if (!converts) return false;
        }

        return true;
    }

    /// <summary>
    ///     Determines whether two signatures name one type even through different assemblies or a forwarding facade.
    /// </summary>
    public static bool IsSame(TypeSignature first, TypeSignature second)
    {
        if (SignatureComparer.Default.Equals(first, second)) return true;

        return (first, second) switch
        {
            (GenericInstanceTypeSignature one, GenericInstanceTypeSignature other)
                => SameDefinition(one.GenericType, other.GenericType)
                   && one.TypeArguments.Count == other.TypeArguments.Count
                   && one.TypeArguments.Zip(other.TypeArguments).All(pair => IsSame(pair.First, pair.Second)),
            (SzArrayTypeSignature one, SzArrayTypeSignature other) => IsSame(one.BaseType, other.BaseType),
            (TypeDefOrRefSignature one, TypeDefOrRefSignature other) => SameDefinition(one.Type, other.Type),
            _ => false
        };
    }

    /// <summary>
    ///     Determines whether a reference of one type may be one of another. A type that cannot be read or has an open
    ///     parameter may convert.
    /// </summary>
    public static bool MayConvert(TypeSignature from, TypeSignature to)
    {
        if (to.ElementType == ElementType.Object || from.NamesGenericParameter() || to.NamesGenericParameter())
            return true;
        if (from is SzArrayTypeSignature fromArray)
            return to is not SzArrayTypeSignature toArray
                ? to.ToTypeDefOrRef().ResolveDefinition() is not { IsInterface: false } holder
                  || holder.IsTypeOf("System", "Array")
                : IsSame(fromArray.BaseType, toArray.BaseType)
                  || (!fromArray.BaseType.IsValueType && MayConvert(fromArray.BaseType, toArray.BaseType));
        if (to is SzArrayTypeSignature) return false;

        if (from.ToTypeDefOrRef().ResolveDefinition() is null || to.ToTypeDefOrRef().ResolveDefinition() is null)
            return true;

        return Reaches(from, to, new HashSet<string>(StringComparer.Ordinal));
    }

    private static bool SameDefinition(ITypeDefOrRef one, ITypeDefOrRef other)
    {
        return one.ResolveDefinition() is { } definition && ReferenceEquals(definition, other.ResolveDefinition());
    }

    // Bases and interfaces are read with the type's own arguments. A string reaches IEnumerable<char> and not
    // IEnumerable<int>.
    private static bool Reaches(TypeSignature type, TypeSignature target, HashSet<string> seen)
    {
        if (!seen.Add(type.FullName)) return false;
        if (IsSame(type, target)) return true;
        if (type is GenericInstanceTypeSignature have && target is GenericInstanceTypeSignature want
                                                      && MayStandFor(have, want))
            return true;
        if (type.ToTypeDefOrRef().ResolveDefinition() is not { } definition) return true;

        var context = GenericContext.FromType(type);
        foreach (var implemented in definition.Interfaces)
            if (implemented.Interface is not { } contract
                || Reaches(contract.ToTypeSignature(false).InstantiateGenericTypes(context), target, seen))
                return true;

        return definition.BaseType is { } baseType
               && Reaches(baseType.ToTypeSignature(false).InstantiateGenericTypes(context), target, seen);
    }
}
