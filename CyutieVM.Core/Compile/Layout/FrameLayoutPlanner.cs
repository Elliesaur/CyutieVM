using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Compile.Layout;

internal static class FrameLayoutPlanner
{
    public static FrameLayout Plan(
        MethodDefinition method,
        EchoCfg cfg,
        SsaContext ssa,
        CallConvention convention,
        CallConvention allocationConvention,
        Func<IMethodDescriptor, int?>? internalCallee,
        Func<IMethodDescriptor, IMethodDescriptor>? resolveCallee = null,
        bool receiversReadTheFrame = false)
    {
        // Every region must be sized before placement because the position of this method's band depends on the total.
        var ehCells = 0;
        if (cfg.ExceptionHandlers.Count > 0)
        {
            // A finally also takes a descriptor. This sizing must agree with the emitted table.
            var (catchDescriptors, finallyLocals, runsFilters) =
                CfgCodeGenerator.EhFrameSizing(cfg, ssa, receiversReadTheFrame);
            ehCells = EhFrame.CellCount(catchDescriptors, finallyLocals, runsFilters);
        }

        // One return buffer of the largest size serves every call site. Each result is read into field SSA values
        // before anything else runs.
        var structBufferSites = StructReturnBufferSites(method, internalCallee, resolveCallee);
        var structBufferCells = structBufferSites.Sum(site => site.Cells);

        // A struct local whose address escapes beyond an immediate stfld or an ldflda plus dup gets a frame region
        // above the return buffer. A byref struct parameter needs none. Address-taken scalar locals join the region.
        IReadOnlyDictionary<object, int>? memoryBackedSlotOffsets = null;
        var memoryBackedCells = 0;
        List<int> zeroInitializedCells = [];
        var memoryBackedReceivers = StructFieldAccess.ComputeMemoryBackedStructs(cfg.Blocks);
        // A local of a framework value type that is only used as a receiver holds a handle in one cell. It is treated
        // like an address-taken scalar.
        var hostHeld = HostValueLocals.Of(cfg.Blocks);
        var memoryLoweredLocals = MemoryLoweredSlots
            .ScalarLocals(ssa.AddressTakenSlots, memoryBackedReceivers)
            .Concat(hostHeld.Where(local => !memoryBackedReceivers.Contains(local)))
            .Distinct()
            .OrderBy(local => local.Index)
            .ToList();
        var memoryLoweredParameters =
            MemoryLoweredSlots.ScalarParameters(ssa.AddressTakenSlots, memoryBackedReceivers);
        var sized = new List<(object Slot, int Size)>();
        foreach (var receiver in memoryBackedReceivers)
        {
            // The size is recursive because a region must span all nested fields.
            var size = receiver switch
            {
                CilLocalVariable local => StructFieldAccess.ShapedSlotCells(local.VariableType),
                Parameter parameter => StructFieldAccess.ShapedSlotCells(parameter.ParameterType),
                _ => null
            } ?? throw new UnsupportedIlException(null,
                "A struct address-taken receiver resolved to no struct type (internal analysis error).");
            sized.Add((receiver, size));
        }

        foreach (var local in memoryLoweredLocals) sized.Add((local, 1));
        foreach (var parameter in memoryLoweredParameters) sized.Add((parameter, 1));

        memoryBackedCells = sized.Sum(slot => slot.Size);

        // This band is above the overflow argument band. Nothing below it moves.
        var reservedCells = ehCells + structBufferCells + memoryBackedCells;
        if (reservedCells > CallConventionSelector.ReservedCellCeiling)
            throw new UnsupportedIlException(null,
                $"This method's own frame regions need {reservedCells} cells but a reserved band holds at most "
                + $"{CallConventionSelector.ReservedCellCeiling}.");

        var placing = Reserving(convention, reservedCells);
        var reduced = Reserving(allocationConvention, reservedCells);

        // Regions are placed from the top down and the handler table is highest.
        var claimed = ehCells;

        Dictionary<int, int> regionCells = [];
        Dictionary<CilInstruction, int>? returnBufferOffsets = null;
        if (structBufferSites.Count > 0)
        {
            returnBufferOffsets = new Dictionary<CilInstruction, int>(ReferenceEqualityComparer.Instance);
            foreach (var (site, cells) in structBufferSites)
            {
                var bufferAt = LiftCore.ReserveSizedRegion(placing, claimed, cells);
                returnBufferOffsets[site] = bufferAt;
                regionCells[bufferAt] = cells;
                claimed += cells;
            }
        }

        if (sized.Count > 0)
        {
            var regionBase = LiftCore.ReserveSizedRegion(placing, claimed, memoryBackedCells);

            var offsets = new Dictionary<object, int>();
            var cursor = regionBase;
            foreach (var (slot, size) in sized)
            {
                offsets[slot] = cursor;
                regionCells[cursor] = size;
                cursor += size;
            }

            // A memory-backed struct parameter's region is seeded from its fields below.
            foreach (var local in memoryLoweredLocals)
                zeroInitializedCells.Add(offsets[local]);

            var unset = new UnsetLocals(method.CilMethodBody!);
            foreach (var local in memoryBackedReceivers.OfType<CilLocalVariable>().Where(unset.Contains))
                zeroInitializedCells.AddRange(Enumerable.Range(offsets[local], regionCells[offsets[local]]));

            memoryBackedSlotOffsets = offsets;
        }

        // A by-value struct parameter arrives as flat fields and its region is seeded from them at method entry. A
        // byref one uses the caller's pointer.
        var structParamPrologueWrites = new List<(int BaseOffset, int FieldOffset, int FlatArgIndex)>();
        if (memoryBackedSlotOffsets is { Count: > 0 })
        {
            Parameter[] byValueEscapingParams = [.. memoryBackedReceivers.OfType<Parameter>()];
            if (byValueEscapingParams.Length > 0 || memoryLoweredParameters.Count > 0)
            {
                // This must compute the same flat argument layout as BlockLowerer.
                var argumentCount = method.Parameters.Count + (method.IsStatic ? 0 : 1);
                var argumentFieldCounts = new int[argumentCount];
                for (var i = 0; i < argumentCount; i++)
                {
                    var paramIndex = method.IsStatic ? i : i - 1;
                    // Nested structs count every leaf field.
                    argumentFieldCounts[i] = paramIndex >= 0 && paramIndex < method.Parameters.Count
                                                             && StructFieldAccess.StructTypeOf(
                                                                     method.Parameters[paramIndex].ParameterType) is
                                                                 { } argPType
                        ? StructFieldAccess.LeafFields(StructShape.FromTypeDefinitionRecursive(argPType)).Count()
                        : 1;
                }

                StructFieldAccess.ComputeFlatArgumentLayout(argumentFieldCounts, out var flatStart, out _);

                foreach (var param in byValueEscapingParams)
                {
                    var paramType = StructFieldAccess.StructTypeOf(param.ParameterType)
                                    ?? throw new UnsupportedIlException(null,
                                        "A by-value memory-backed struct parameter resolved to no struct type "
                                        + "(internal analysis error).");
                    var shape = StructShape.FromTypeDefinitionRecursive(paramType);
                    var baseOffset = memoryBackedSlotOffsets![param];
                    // flatStart counts an instance receiver and param.Index does not.
                    var flatBase = flatStart[method.IsStatic ? param.Index : param.Index + 1];
                    // Union leaves share a cell and the last write wins. This is safe only because
                    // StructShape.IsCellWideScalar limits sharing to 64-bit values with identical bits.
                    var flatIndex = 0;
                    foreach (var leaf in StructFieldAccess.LeafFields(shape))
                    {
                        structParamPrologueWrites.Add((baseOffset, leaf.Offset, flatBase + flatIndex));
                        flatIndex++;
                    }
                }

                foreach (var parameter in memoryLoweredParameters)
                    structParamPrologueWrites.Add((memoryBackedSlotOffsets![parameter], 0,
                        flatStart[method.IsStatic ? parameter.Index : parameter.Index + 1]));
            }
        }

        // A handler entry also has no predecessors and is excluded. Single is not used because the per-method fallback
        // does not catch its exception.
        Block? structParamPrologueBlock = null;
        if (structParamPrologueWrites.Count > 0)
        {
            HashSet<Block> unwound = new(ReferenceEqualityComparer.Instance);
            foreach (var region in cfg.ExceptionHandlers)
            foreach (var handler in region.Handlers)
            {
                unwound.Add(handler.HandlerEntry);
                if (handler.FilterBlocks is { Count: > 0 } filter)
                    unwound.Add(filter[0]);
            }

            List<Block> entries = [.. cfg.Blocks.Where(b => b.Predecessors.Count == 0 && !unwound.Contains(b))];
            if (entries.Count != 1)
                throw new UnsupportedIlException(null,
                    "This method's memory-backed parameter(s) need a unique entry block to seed their storage at; an "
                    + "ambiguous predecessor-free block set (e.g. exception handlers) does not provide one.");
            structParamPrologueBlock = entries[0];
        }

        return new FrameLayout
        {
            AllocationConvention = reduced,
            ReturnBufferOffsets = returnBufferOffsets,
            MemoryBackedSlotOffsets = memoryBackedSlotOffsets,
            RegionCells = regionCells,
            ZeroInitializedCells = zeroInitializedCells,
            ParameterPrologueWrites = structParamPrologueWrites,
            ParameterPrologueBlock = structParamPrologueBlock
        };
    }

    private static IReadOnlyList<(CilInstruction Site, int Cells)> StructReturnBufferSites(
        MethodDefinition method, Func<IMethodDescriptor, int?>? internalCallee,
        Func<IMethodDescriptor, IMethodDescriptor>? resolveCallee)
    {
        if (internalCallee is null || method.CilMethodBody is null) return [];

        List<(CilInstruction Site, int Cells)> sites = [];
        foreach (var ins in method.CilMethodBody.Instructions)
            // A callvirt can need a buffer too. It is sized from the callee that the lowering calls. For generics that
            // is the monomorphized clone.
            if (ins.OpCode.Code is CilCode.Call or CilCode.Callvirt
                && ins.Operand is IMethodDescriptor operand
                && (resolveCallee is null ? operand : resolveCallee(operand)) is { } callee
                && (internalCallee(callee) is not null || OwnDefinitions.FindMethod(callee) is { IsVirtual: true })
                && callee.Signature is { } sig
                && StructFieldAccess.StructReturnNeedsBuffer(sig.ReturnType)
                && StructFieldAccess.StructTypeOf(sig.ReturnType) is { } retTypeDef)
                sites.Add((ins, StructShape.FromTypeDefinitionRecursive(retTypeDef).Size));
            // A constructor with its own body builds the struct in a buffer that needs the size of a return buffer.
            else if (ins.OpCode.Code == CilCode.Newobj
                     && ins.Operand is IMethodDescriptor created
                     && (resolveCallee is null ? created : resolveCallee(created)) is MethodDefinition constructor
                     && internalCallee(constructor) is not null
                     && StructFieldAccess.StructCtorTypeOf(constructor) is { } built
                     && StructShape.FromTypeDefinitionRecursive(built) is var builtShape
                     && !StructFieldAccess.TryTrivialPositionalCtor(constructor, builtShape, out _))
                sites.Add((ins, builtShape.Size));

        return sites;
    }

    private static CallConvention Reserving(CallConvention convention, int cells)
    {
        return new CallConvention
        {
            MethodId = convention.MethodId,
            FrameSize = convention.FrameSize + cells,
            ReservedCellCount = cells,
            SpillBaseOffset = convention.SpillBaseOffset,
            SpillSlotCount = convention.SpillSlotCount,
            SavedRaOffset = convention.SavedRaOffset,
            SavedFpOffset = convention.SavedFpOffset,
            Arguments = convention.Arguments,
            ReturnValue = convention.ReturnValue,
            CalleeSaved = convention.CalleeSaved
        };
    }
}
