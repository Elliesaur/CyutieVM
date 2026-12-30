using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Decides from metadata alone what kind of reference is made.</summary>
internal static class ReferenceKindRule
{
    public static ReferenceKind Produced(
        CilInstruction instruction, int? typeId, ReferenceKind held, CopiedArrayTypes copiedArrays)
    {
        if (typeId is not null) return ReferenceKind.Pointer;
        if (instruction.IsLdloc() || instruction.IsLdarg()) return held;
        if (IsHostMade(instruction, copiedArrays)) return ReferenceKind.Handle;

        return instruction.OpCode.Code is CilCode.Ldfld or CilCode.Ldsfld
               && MetadataFacts.LoadsOnlyHostObjects(instruction)
            ? ReferenceKind.Handle
            : ReferenceKind.Unknown;
    }

    public static bool IsHostMade(CilInstruction instruction, CopiedArrayTypes copiedArrays)
    {
        // The lowering records the kind of a returned array that is copied in.
        return instruction.OpCode.Code switch
        {
            CilCode.Ldstr => true,
            CilCode.Call or CilCode.Callvirt => instruction.Operand is IMethodDescriptor callee
                                                && OwnDefinitions.FindMethod(callee) is null
                                                && callee.Signature?.ReturnType is { } returned
                                                && (returned is SzArrayTypeSignature
                                                    ? copiedArrays.CopiedElementType(callee) is null
                                                    : MetadataFacts.ReturnsOnlyHostObjects(callee)),
            _ => false
        };
    }

    /// <summary>
    ///     Determines whether a local or parameter has a type that only the host makes. It then holds a host object
    ///     whatever stored it.
    /// </summary>
    public static bool HoldsOnlyHostObjects(MethodDefinition method, SsaVariable variable)
    {
        var declared = variable switch
        {
            { IsParameter: true, Index: >= 0 } when variable.Index < method.Parameters.Count =>
                method.Parameters[variable.Index].ParameterType,
            { IsLocal: true } when method.CilMethodBody is { } body && variable.Index < body.LocalVariables.Count =>
                body.LocalVariables[variable.Index].VariableType,
            _ => null
        };

        return MetadataFacts.IsHostObjectSlot(declared);
    }

    public static ReferenceKind OfParameter(
        MethodDefinition method, int signatureIndex, IReadOnlySet<MethodDefinition> hostEntered)
    {
        if (signatureIndex < 0 || signatureIndex >= method.Parameters.Count) return ReferenceKind.Unknown;

        return MetadataFacts.IsHostObjectSlot(method.Parameters[signatureIndex].ParameterType)
               || hostEntered.Contains(method)
            ? ReferenceKind.Handle
            : ReferenceKind.Unknown;
    }
}
