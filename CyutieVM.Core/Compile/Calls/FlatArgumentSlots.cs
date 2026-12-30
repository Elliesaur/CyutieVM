using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>The flat argument slots of a method after struct scalarization.</summary>
internal static class FlatArgumentSlots
{
    public static int Of(int[] layout, int physicalIndex)
    {
        return physicalIndex >= 0 && physicalIndex < layout.Length ? layout[physicalIndex] : physicalIndex;
    }

    public static int ReceivedCount(MethodDefinition method)
    {
        var physical = method.Parameters.Count + (method.IsStatic ? 0 : 1);
        var flat = 0;
        for (var i = 0; i < physical; i++)
        {
            var paramIndex = method.IsStatic ? i : i - 1;
            flat += paramIndex >= 0 && paramIndex < method.Parameters.Count
                                    && StructFieldAccess.StructTypeOf(method.Parameters[paramIndex].ParameterType) is
                                        { } structType
                ? StructFieldAccess.LeafFields(StructShape.FromTypeDefinitionRecursive(structType)).Count()
                : 1;
        }

        // A method that returns a struct of more than one cell receives a hidden pointer to the caller's return buffer.
        if (method.Signature is { } signature && StructFieldAccess.StructReturnNeedsBuffer(signature.ReturnType))
            flat++;

        return flat;
    }

    /// <summary>Gets for each flat slot whether it contains a host object.</summary>
    public static IReadOnlyList<bool> HostObjectSlots(MethodDefinition method)
    {
        List<bool> held = [];
        if (!method.IsStatic) held.Add(method.DeclaringType is { IsValueType: false });

        foreach (var parameter in method.Parameters)
        {
            var declared = parameter.ParameterType;
            if (StructFieldAccess.StructTypeOf(declared) is { } structType)
            {
                held.AddRange(
                    Enumerable.Repeat(
                        false,
                        StructFieldAccess.LeafFields(StructShape.FromTypeDefinitionRecursive(structType)).Count()));

                continue;
            }

            held.Add(
                declared is SzArrayTypeSignature or ArrayTypeSignature
                || HostObjectTypes.IsPassedAsHostObject(declared));
        }

        if (method.Signature is { } signature && StructFieldAccess.StructReturnNeedsBuffer(signature.ReturnType))
            held.Add(false);

        return held;
    }
}
