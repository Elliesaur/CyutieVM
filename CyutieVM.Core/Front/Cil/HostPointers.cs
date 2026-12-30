using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Finds methods that use a native pointer. The VM cannot run them.</summary>
internal static class HostPointers
{
    /// <summary>
    ///     Returns the reason a method with a native pointer must stay CLR code. Returns <c>null</c> if it uses none.
    /// </summary>
    public static string? Refusal(MethodDefinition method)
    {
        if (method.CilMethodBody is { } body)
            foreach (var local in body.LocalVariables)
                if (IsPointer(local.VariableType))
                    return "the method holds a native pointer in a local. A native pointer addresses host memory in "
                           + "bytes but this machine addresses its own cells";

        if (method.Signature is not { } signature) return null;

        if (IsPointer(signature.ReturnType) || signature.ParameterTypes.Any(IsPointer))
            return "the method takes or returns a native pointer that addresses host memory in bytes but this machine "
                   + "addresses its own cells";

        return null;
    }

    private static bool IsPointer(TypeSignature? type)
    {
        while (true)
        {
            switch (type)
            {
                case PointerTypeSignature or PinnedTypeSignature:
                    return true;
                case ByReferenceTypeSignature byRef:
                    type = byRef.BaseType;
                    break;
                case CustomModifierTypeSignature modified:
                    type = modified.BaseType;
                    break;
                default:
                    return false;
            }
        }
    }
}
