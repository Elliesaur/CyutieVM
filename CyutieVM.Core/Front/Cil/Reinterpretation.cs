using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Recognizes the framework's unchecked reinterpretation of one reference as another type.</summary>
internal static class Reinterpretation
{
    public static bool IsReferenceAs(IMethodDescriptor? callee)
    {
        if (callee is not MethodSpecification { Method: { } opened } specification) return false;
        if (opened.Name?.ToString() != "As") return false;
        if (opened.DeclaringType?.IsTypeOf("System.Runtime.CompilerServices", "Unsafe") != true) return false;
        if (specification.Signature?.TypeArguments.Count != 1) return false;
        if (opened.Signature is not { HasThis: false, ParameterTypes: [CorLibTypeSignature taken] }) return false;

        return taken.ElementType == AsmResolver.PE.DotNet.Metadata.Tables.ElementType.Object;
    }
}
