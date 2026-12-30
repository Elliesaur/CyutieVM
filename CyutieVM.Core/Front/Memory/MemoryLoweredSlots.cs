using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Memory;

internal static class MemoryLoweredSlots
{
    public static IReadOnlyList<CilLocalVariable> ScalarLocals(
        IReadOnlySet<object> addressTakenSlots,
        IReadOnlySet<object> memoryBackedStructs)
    {
        return
        [
            .. addressTakenSlots
                .OfType<CilLocalVariable>()
                .Where(local => !memoryBackedStructs.Contains(local)
                                && IsSingleCellSlot(local.VariableType))
                .OrderBy(local => local.Index)
        ];
    }

    public static IReadOnlyList<Parameter> ScalarParameters(
        IReadOnlySet<object> addressTakenSlots,
        IReadOnlySet<object> memoryBackedStructs)
    {
        return
        [
            .. addressTakenSlots
                .OfType<Parameter>()
                // A byref struct parameter already resolves to the caller's storage.
                .Where(parameter => !memoryBackedStructs.Contains(parameter)
                                    && StructFieldAccess.ByRefStructTypeOf(parameter.ParameterType) is null
                                    && IsSingleCellSlot(parameter.ParameterType))
                .OrderBy(parameter => parameter.Index)
        ];
    }

    public static bool IsSingleCellSlot(TypeSignature type)
    {
        if (CorLibScalars.Of(type) is not null)
            return true;

        return type switch
        {
            PointerTypeSignature or ByReferenceTypeSignature or FunctionPointerTypeSignature => true,
            SzArrayTypeSignature or ArrayTypeSignature => true,
            CorLibTypeSignature { ElementType: ElementType.Object or ElementType.String } => true,
            TypeDefOrRefSignature named => IsNamedSingleCell(named, named.Type),
            GenericInstanceTypeSignature generic => IsNamedSingleCell(generic, generic.GenericType),
            _ => false
        };
    }

    // A boxed framework value is one cell that contains the handle.
    private static bool IsNamedSingleCell(TypeSignature signature, ITypeDefOrRef named)
    {
        return !signature.IsValueType || named.IsEnum() || HostValueLocals.IsHostSlotType(signature);
    }
}
