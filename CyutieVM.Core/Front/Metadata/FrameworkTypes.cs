using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Metadata;

internal static class FrameworkTypes
{
    /// <summary>
    ///     The full name of <c>System.Delegate</c>. It is also the key of every delegate of unknown type.
    /// </summary>
    public const string DelegateName = "System.Delegate";

    public const string MulticastDelegateName = "System.MulticastDelegate";

    public static bool IsStringBuilder(ITypeDescriptor? type)
    {
        return type is not null && type.IsTypeOf("System.Text", "StringBuilder");
    }

    public static bool IsDelegate(ITypeDescriptor? type)
    {
        return type is not null && type.IsTypeOf("System", "Delegate");
    }

    public static bool IsDelegateBase(ITypeDescriptor? type)
    {
        return type is not null && (type.IsTypeOf("System", "Delegate") || type.IsTypeOf("System", "MulticastDelegate"));
    }

    public static bool IsDelegateBase(TypeSignature? signature)
    {
        return signature is TypeDefOrRefSignature { Type: { } type } && IsDelegateBase(type);
    }

    public static bool IsDelegateBaseName(string? name)
    {
        return name is DelegateName or MulticastDelegateName;
    }

    public static bool IsThreadStatic(IHasCustomAttribute member)
    {
        return member.HasCustomAttribute("System", "ThreadStaticAttribute");
    }

    public static bool IsThreadStaticAttribute(CustomAttribute attribute)
    {
        return attribute.Constructor?.DeclaringType?.IsTypeOf("System", "ThreadStaticAttribute") == true;
    }

    public static ITypeDefOrRef? OpenType(ITypeDescriptor? type)
    {
        return type switch
        {
            TypeSpecification { Signature: { } signature } => signature.GetUnderlyingTypeDefOrRef(),
            ITypeDefOrRef named => named,
            _ => null
        };
    }

    /// <summary>Returns null for an adorned form and otherwise the type a signature names directly.</summary>
    public static ITypeDefOrRef? NamedType(TypeSignature signature)
    {
        return signature is TypeDefOrRefSignature or GenericInstanceTypeSignature
            ? signature.GetUnderlyingTypeDefOrRef()
            : null;
    }
}
