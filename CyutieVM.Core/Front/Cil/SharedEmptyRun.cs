using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Recognises calls to <c>Array.Empty</c>.</summary>
internal static class SharedEmptyRun
{
    public static TypeSignature? ElementOf(IMethodDescriptor? callee)
    {
        if (callee is not MethodSpecification { Method: { } opened } specification) return null;
        if (opened.Name?.ToString() != "Empty") return null;
        if (opened.DeclaringType?.IsTypeOf("System", "Array") != true) return null;
        if (opened.Signature is not { HasThis: false, ParameterTypes.Count: 0 }) return null;

        return specification.Signature?.TypeArguments is [{ } element] ? element : null;
    }

    public static TypeSignature? MadeByEngine(IMethodDescriptor? callee)
    {
        return ElementOf(callee) is { } element && !MetadataFacts.IsHostObjectSlot(element.MakeSzArrayType())
            ? element
            : null;
    }
}
