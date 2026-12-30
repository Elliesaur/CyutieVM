using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Cil;

internal static class GenericMentions
{
    public static bool In(TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(In),
            TypeSpecificationSignature { BaseType: { } inner } => In(inner),
            _ => false
        };
    }

    public static bool In(MethodSignature signature)
    {
        return In(signature.ReturnType) || signature.ParameterTypes.Any(In);
    }
}
