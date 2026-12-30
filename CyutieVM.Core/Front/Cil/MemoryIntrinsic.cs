using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Recognises the two calls that are the machine's own load and store.</summary>
internal static class MemoryIntrinsic
{
    public static bool IsPeek(IMethodDescriptor? callee)
    {
        return Matches(callee, "Peek", 1)
               && callee!.Signature!.ReturnType.IsTypeOf("System", "Int64");
    }

    public static bool IsPoke(IMethodDescriptor? callee)
    {
        return Matches(callee, "Poke", 2)
               && callee!.Signature!.ReturnType.IsTypeOf("System", "Void");
    }

    private static bool Matches(IMethodDescriptor? callee, string name, int parameters)
    {
        if (callee?.Name?.ToString() != name) return false;
        if (callee.DeclaringType?.IsTypeOf("CyutieVM.Core.Vm.TinyVm", "Mem") != true) return false;
        if (callee.Signature is not { } signature) return false;
        if (signature.HasThis || signature.ParameterTypes.Count != parameters) return false;

        foreach (var parameter in signature.ParameterTypes)
            if (CorLibScalars.ElementTypeOf(parameter) != ElementType.I8)
                return false;

        return true;
    }
}
