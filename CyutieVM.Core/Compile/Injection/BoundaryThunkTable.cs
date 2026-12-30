using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Fallbacks;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Metadata.Extensions;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the delegates and thunks that a stub passes to the runtime.</summary>
internal static class BoundaryThunkTable
{
    /// <summary>Emits code that leaves the array of host calls on the stack.</summary>
    public static (TypeDefinition Holder, string[] Interleaved, string[] Depth) Emit(
        ModuleDefinition module,
        TypeDefinition stubType,
        CilInstructionCollection il,
        InjectedRuntime injected,
        IReadOnlyList<ExternalCallInfo> calls,
        IMethodDescriptor typeFromHandle,
        UntypedFallbackSelection written,
        KeySchedule keys,
        InjectedNameStyle style,
        int variant,
        DissolvedEntryPlan entries,
        IReadOnlyDictionary<MethodDefinition, int> levels,
        IReadOnlySet<MethodDefinition> wrapped,
        IReadOnlyDictionary<MethodDefinition, int> addresses)
    {
        // Each external gets its own delegate because a MethodBase array beside an index array would reveal the whole
        // boundary. Two runs of shape names follow the thunk names for the interleaved and depth paths.
        var shapeSlots = variant < 1 ? 1 : variant;
        var thunkNames = RuntimeRenamer.DrawEmittedNames(
            keys, calls.Count + 1 + (shapeSlots * 2), "thunks", style);
        var interleavedShapeNames = thunkNames.Skip(calls.Count + 1).Take(shapeSlots).ToArray();
        var depthShapeNames = thunkNames.Skip(calls.Count + 1 + shapeSlots).Take(shapeSlots).ToArray();
        // The thunks are nested in the stub. A separate top level type would show them as part of the program.
        var thunkHolder = new TypeDefinition(
            null,
            thunkNames[0],
            TypeAttributes.NestedAssembly | TypeAttributes.Abstract | TypeAttributes.Sealed
            | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);
        stubType.NestedTypes.Add(thunkHolder);

        il.Add(CilOpCodes.Ldc_I4, calls.Count);
        il.Add(CilOpCodes.Newarr, injected.CallDelegate!);
        for (var i = 0; i < calls.Count; i++)
        {
            var descriptor = calls[i].Descriptor
                             ?? throw new InvalidOperationException(
                                 $"HostCall {i} has no operand to re-import.");

            // A method at a level has no CLR body and its thunk enters the level. A method in wrapped keeps its body
            // for CLR callers and takes the ordinary path.
            var thunk = descriptor is MethodDefinition placed
                        && levels.TryGetValue(placed, out var level)
                        && !wrapped.Contains(placed)
                        && addresses.TryGetValue(placed, out var address)
                ? LevelThunkEmitter.Emit(
                    module, thunkHolder, injected, thunkNames[i + 1], address, level,
                    placed.Signature!.ParameterTypes.Count,
                    !placed.Signature!.ReturnType.IsVoid())
                : ExternalThunkEmitter.Emit(
                    module, thunkHolder, injected, descriptor, thunkNames[i + 1], typeFromHandle,
                    calls[i].Descriptor is MethodDefinition callee && written.CallsHost(callee),
                    HostHolderOperands.Read(calls[i].Reference.HostOperandSignature), entries);
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldnull);
            il.Add(CilOpCodes.Ldftn, thunk);
            il.Add(CilOpCodes.Newobj, injected.CallConstructor!);
            il.Add(CilOpCodes.Stelem_Ref);
        }

        return (thunkHolder, interleavedShapeNames, depthShapeNames);
    }
}
