using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Metadata;

internal static class OwnDefinitions
{
    public static MethodDefinition? FindMethod(object? operand)
    {
        switch (operand)
        {
            case MethodDefinition method:
                return method;
            case MethodSpecification { Method: { } inner }:
                return FindMethod(inner);
            case MemberReference { Signature: MethodSignature } reference:
                return FindReferenced(reference);
            default:
                return null;
        }
    }

    public static TypeDefinition? FindType(ITypeDefOrRef? type)
    {
        return type switch
        {
            TypeDefinition definition => definition,
            TypeSpecification { Signature: { } signature } => FindType(signature),
            _ => null
        };
    }

    public static TypeDefinition? FindType(TypeSignature? signature)
    {
        return FindType(signature?.GetUnderlyingTypeDefOrRef());
    }

    private static MethodDefinition? FindReferenced(MemberReference reference)
    {
        if (FindType(reference.DeclaringType) is not { } owner) return null;

        // A method found on a base type does not count.
        var context = owner.DeclaringModule?.RuntimeContext;
        return reference.TryResolve(context, out var found)
               && found is MethodDefinition method
               && method.DeclaringType == owner
            ? method
            : null;
    }
}
