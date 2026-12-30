using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Collections;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Chooses the owned template for a framework query operator.</summary>
internal static class QueryTemplates
{
    /// <summary>Returns the template for a query operator or null if none fits.</summary>
    public static Type? For(string name, int arguments, bool ownedSource, bool structResult, bool rebuiltResult)
    {
        // A projection into an owned struct runs in the engine even over a host sequence. An array is copied again for
        // each walk.
        return arguments switch
        {
            1 when ownedSource => typeof(CustomLinq<>),
            2 when ownedSource && IsOrdering(name) => typeof(CustomOrdering<,>),
            2 when ownedSource && structResult => typeof(CustomProjection<,>),
            2 when ownedSource => typeof(CustomForeignProjection<,>),
            2 when structResult && name is "Select" or "SelectMany" => typeof(CustomInwardProjection<,>),
            // The owned operator makes the rebuilt dictionary and walks any sequence.
            3 when (ownedSource || rebuiltResult) && (name != "Zip" || !structResult)
                => typeof(CustomKeyedProjection<,,>),
            _ => null
        };
    }

    /// <summary>Determines whether a template declares a member matching a framework member.</summary>
    public static bool Declares(Type template, MemberReference reference)
    {
        if (reference.Signature is not MethodSignature declared) return false;

        var name = reference.Name?.ToString();
        var kind = reference.DeclaringType is TypeSpecification
            ? GenericParameterType.Type
            : GenericParameterType.Method;
        var binding = BindingFlags.Public | (declared.HasThis ? BindingFlags.Instance : BindingFlags.Static);
        IEnumerable<MethodBase> candidates = name == ".ctor"
            ? template.GetConstructors(binding)
            : template.GetMethods(binding).Where(method => method.Name == name);

        return candidates.Any(method =>
            method.GetParameters() is var parameters
            && parameters.Length == declared.ParameterTypes.Count
            && parameters.Zip(declared.ParameterTypes)
                .All(pair => Matches(pair.First.ParameterType, pair.Second, kind)));
    }

    private static bool IsOrdering(string name)
    {
        return name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending";
    }

    // A template's generic method parameter never matches.
    private static bool Matches(Type type, TypeSignature signature, GenericParameterType kind)
    {
        if (type.IsGenericParameter)
            return type.DeclaringMethod is null
                   && signature is GenericParameterSignature parameter
                   && parameter.ParameterType == kind
                   && parameter.Index == type.GenericParameterPosition;

        if (type.IsSZArray)
            return signature is SzArrayTypeSignature array && Matches(type.GetElementType()!, array.BaseType, kind);

        if (!type.IsGenericType) return signature.FullName == type.FullName;

        var arguments = type.GetGenericArguments();

        return signature is GenericInstanceTypeSignature generic
               && generic.GenericType.FullName == ConstructedTypeCloner.FrameworkNameOf(type.GetGenericTypeDefinition())
               && generic.TypeArguments.Count == arguments.Length
               && arguments.Zip(generic.TypeArguments).All(pair => Matches(pair.First, pair.Second, kind));
    }
}
