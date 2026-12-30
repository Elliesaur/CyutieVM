using AsmResolver.DotNet;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Finds the parameter through which a body receives the engine's state object.</summary>
internal static class StateParameter
{
    public static Parameter? In(MethodDefinition method, TypeSignature? type)
    {
        if (type is null) return null;

        var types = method.Signature?.ParameterTypes;
        if (types is null) return null;

        for (var at = 0; at < types.Count; at++)
            if (SignatureComparer.Default.Equals(types[at], type))
                return method.Parameters[at];

        return null;
    }
}
