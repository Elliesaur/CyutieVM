using System.Text;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Builds the key that determines which methods a <c>calli</c> may reach.</summary>
internal static class CallSignatureKey
{
    private const string Reference = "class";

    internal static string? For(MethodSignature signature)
    {
        if (signature.ReturnType is null || Named(signature.ReturnType) is not { } returnType) return null;

        var key = new StringBuilder();
        key.Append(signature.HasThis ? "instance " : "static ");
        key.Append(returnType);
        key.Append('(');
        for (var i = 0; i < signature.ParameterTypes.Count; i++)
        {
            if (i > 0) key.Append(',');
            if (signature.ParameterTypes[i] is not { } type || Named(type) is not { } parameter) return null;
            key.Append(parameter);
        }

        key.Append(')');
        return key.ToString();
    }

    // Variance lets a call through one reference type reach a method declared with another. All reference types share
    // one name.
    private static string? Named(TypeSignature type)
    {
        return type is not (ByReferenceTypeSignature or PointerTypeSignature or GenericParameterSignature)
               && !type.IsVoid() && !type.IsValueType
            ? Reference
            : type.FullName;
    }

    /// <summary>Counts the arguments of a signature and its receiver.</summary>
    internal static int ArgCountOf(MethodSignature signature)
    {
        return signature.ParameterTypes.Count + (signature.HasThis ? 1 : 0);
    }
}
