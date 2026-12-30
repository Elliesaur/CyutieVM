using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Structs;

/// <summary>Describes the cells a delegate dissolves into and how one is recognized.</summary>
internal static class DelegateShape
{
    /// <summary>The cell with the object the call is made on or zero when there is none.</summary>
    internal const int TargetCell = 0;

    /// <summary>The cell with the target's code address.</summary>
    internal const int AddressCell = 1;

    /// <summary>The cell with the delegate's type number. It exists only where the compile numbers the types.</summary>
    internal const int TypeCell = 2;

    internal const int Cells = 2;

    internal const int TypedCells = 3;

    internal const string InvokeName = "Invoke";

    internal static bool IsDelegateConstructor(IMethodDescriptor? ctor)
    {
        if (ctor?.DeclaringType is not { } declaring) return false;

        return declaring is TypeDefinition declared
            ? DerivesFromDelegate(declared)
            : TakesTargetAndAddress(ctor.Signature);
    }

    internal static bool DerivesFromDelegate(TypeDefinition type)
    {
        return type.IsDelegate;
    }

    /// <summary>
    ///     Determines whether a call is <c>Invoke</c> on a delegate type in <paramref name="constructed" />.
    /// </summary>
    internal static bool IsInvoke(IMethodDescriptor? callee, IReadOnlySet<string>? constructed)
    {
        if (constructed is null || callee is null) return false;
        if (callee.Name?.ToString() != InvokeName) return false;
        if (callee.Signature is not { HasThis: true }) return false;

        return (callee.DeclaringType?.FullName is { } name && constructed.Contains(name))
               || (VarianceKey(callee.DeclaringType) is { } key && constructed.Contains(key));
    }

    /// <summary>
    ///     Returns the key shared by instantiations that variance converts between. It is the generic type with every
    ///     reference argument treated as any. Other types give null.
    /// </summary>
    internal static string? VarianceKey(ITypeDescriptor? type)
    {
        return type is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? $"{generic.GenericType.FullName}<{string.Join(",", generic.TypeArguments.Select(Variant))}>"
            : null;

        static string Variant(TypeSignature argument)
        {
            return argument.IsValueType ? argument.FullName : "*";
        }
    }

    internal static MethodSignature? InvokeSignature(IMethodDescriptor? callee)
    {
        if (callee?.Signature is not { } signature) return null;

        return callee.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? signature.InstantiateGenericTypes(GenericContext.FromType(instance))
            : signature;
    }

    internal static string? ConstructedName(IMethodDescriptor? ctor)
    {
        return ctor?.DeclaringType?.FullName;
    }

    private static bool TakesTargetAndAddress(MethodSignature? signature)
    {
        return signature is { HasThis: true, ParameterTypes.Count: 2 }
               && signature.ParameterTypes[0]?.IsTypeOf("System", "Object") == true
               && signature.ParameterTypes[1]?.IsTypeOf("System", "IntPtr") == true;
    }
}
