using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

internal sealed partial class CfgCodeGenerator
{
    private void BuildExceptionFrame()
    {
        if (_cfg.ExceptionHandlers.Count == 0)
            return;

        // Echo models a region as catch clauses only or as a single finally.
        var catchRegions = new List<EhRegion>();

        // Includes finally regions because the unwinder walks them too. Nesting follows protected set containment and
        // matches where .NET runs a finally.
        var clauseRegions = new List<EhRegion>();
        foreach (var region in _cfg.ExceptionHandlers)
        {
            foreach (var handler in region.Handlers)
            {
                _handlerEntries.Add(handler.HandlerEntry);
                switch (handler.Kind)
                {
                    case HandlerKind.Catch:
                        break;
                    case HandlerKind.Filter:
                        ValidateFilterShape(handler);
                        // A filter entry has no predecessors because the unwinder enters it without a CFG edge. It is
                        // not the method's entry.
                        _handlerEntries.Add(handler.FilterBlocks![0]);
                        foreach (var filterBlock in handler.FilterBlocks)
                            _filterBlocks.Add(filterBlock);
                        break;
                    case HandlerKind.Finally:
                        ValidateFinallyShape(handler);

                        foreach (var handlerBlock in handler.HandlerBlocks)
                        {
                            _finallyBlocks.Add(handlerBlock);
                            if (EndsFinally(handlerBlock)) _finallyReturns.Add(handlerBlock);
                        }

                        _finallyRegions.Add(([.. region.ProtectedBlocks], handler.HandlerEntry,
                            region.ProtectedBlocks.Count));
                        break;
                    default:
                        // A fault handler runs during an unwind without deciding it and the search never matches its
                        // clause.
                        throw new UnsupportedIlException(null,
                            $"The unified CFG backend supports catch, filter and finally handlers. A {handler.Kind} "
                            + "handler falls back to a renamed CLR method.");
                }
            }

            if (region.Handlers.All(h => h.Kind is HandlerKind.Catch or HandlerKind.Filter))
                catchRegions.Add(region);

            clauseRegions.Add(region);
        }

        // The locals that handlers share through the frame. A parameter among them needs a prologue store that entry
        // methods lack.
        var finallyLocals = HandlerTouchedLocals(_cfg, _ssa, _receiversReadTheFrame);
        if (_isEntryMethod)
            foreach (var v in finallyLocals)
                if (v.IsParameter)
                    throw new UnsupportedIlException(null,
                        "A handler shares a parameter of the entry method with what it protects but the entry method "
                        + "has no prologue to store it to the shared cell. The method falls back.");

        // A finally gets a descriptor without a mask. The unwinder knows it by kind and runs it on the way past.
        var enclosing = ComputeEnclosingSlots(clauseRegions);
        var descriptors = new List<EhDescriptor>();
        Dictionary<EhRegion, int> regionFirstSlot = new(ReferenceEqualityComparer.Instance);
        foreach (var region in clauseRegions)
        {
            var firstSlot = descriptors.Count;
            foreach (var handler in region.Handlers)
            {
                var slot = descriptors.Count;
                descriptors.Add(new EhDescriptor(
                    slot,
                    handler.Kind is HandlerKind.Filter or HandlerKind.Finally
                        ? ExceptionMask.None
                        : CatchMaskOf(handler.CatchType?.FullName),
                    enclosing[slot],
                    handler.HandlerEntry,
                    handler.Kind == HandlerKind.Filter ? handler.FilterBlocks![0] : null,
                    handler.Kind == HandlerKind.Finally));
            }

            regionFirstSlot[region] = firstSlot;
        }

        // The table is the topmost reserved region. The frame planner and this code must derive its base from the same
        // cell count.
        var (sizedClauses, sizedFinallyLocals, sizedRunsFilters) = EhFrameSizing(_cfg, _ssa, _receiversReadTheFrame);
        var frame = EhFrame.Build(
            _convention.FrameSize - EhFrame.CellCount(sizedClauses, sizedFinallyLocals, sizedRunsFilters),
            descriptors, finallyLocals.Count, _convention.SpillBaseOffset, _convention.SpillSlotCount);
        _ehFrame = frame;

        // Arms each protected block with the first clause of its innermost region.
        foreach (var block in _cfg.Blocks)
            if (_cfg.Protecting(block) is { } guarding)
                _blockProtectingDesc[block] = frame.DescriptorOffset(regionFirstSlot[guarding]);

        // Forces every SSA version of a finally local into one frame cell to give the subroutine one home from any
        // context.
        if (finallyLocals.Count > 0)
        {
            var localSlot = new Dictionary<SsaVariable, int>();
            for (var i = 0; i < finallyLocals.Count; i++)
                localSlot[finallyLocals[i]] = frame.FinallyLocalOffset(i) - _convention.SpillBaseOffset;

            var forced = new Dictionary<SsaValue, int>();
            foreach (var v in _ssa.Definitions)
                if (localSlot.TryGetValue(v.Variable, out var slot))
                    forced[v] = slot;
            _allocation = _allocation.WithForcedSlots(forced);
        }
    }

    private IReadOnlyCollection<string> CouldRaise(Block block, IReadOnlyCollection<Block> island)
    {
        if (!_blockCodes.TryGetValue(block, out var code)) return ["an unlowered block"];

        var untested = GuardedReferences.GetNotTestedReason(block, island);

        SortedSet<string> reasons = new(StringComparer.Ordinal);
        foreach (var (_, nodes) in code.Graph.Classes())
        foreach (var node in nodes)
        {
            if (node.Op == ENodeOp.Call)
            {
                if (_noRaise.Contains(_bodyOfIndex?.Invoke((int)node.Aux))) continue;

                reasons.Add("a call to a body that may raise");

                continue;
            }

            // A null check on a reference the program already tested cannot fire.
            if (node.Op == ENodeOp.NullCheck)
            {
                if (untested is null) continue;

                reasons.Add($"NullCheck ({untested})");

                continue;
            }

            if (!CannotRaiseOp(node.Op)) reasons.Add(node.Op.ToString());
        }

        return reasons;
    }

    private static bool CannotRaiseOp(ENodeOp op)
    {
        return op is ENodeOp.Const or ENodeOp.Param or ENodeOp.BlockInput or ENodeOp.Effect
            or ENodeOp.Region or ENodeOp.Return or ENodeOp.SelectOnCompare or ENodeOp.Select
            or ENodeOp.Add or ENodeOp.Sub or ENodeOp.Mul
            or ENodeOp.And or ENodeOp.Or or ENodeOp.Xor or ENodeOp.Not
            or ENodeOp.Shl or ENodeOp.Shr or ENodeOp.Cmp or ENodeOp.Truncate
            or ENodeOp.Load or ENodeOp.Store or ENodeOp.FrameAddr or ENodeOp.MethodAddr;
    }

    internal static NonRaisingMethods FindNonRaisingMethods(IEnumerable<MethodDefinition> roots, bool allowHost)
    {
        return NonRaisingMethods.Build(roots, CanRaiseAlone, (MethodDefinition owner, int at, out MethodDefinition? callee) =>
            JudgeRaise(owner.CilMethodBody!.Instructions[at], allowHost, out callee));
    }

    private static bool CanRaiseAlone(MethodDefinition method)
    {
        return (method.IsVirtual && !method.IsFinal) || method.CilMethodBody!.ExceptionHandlers.Count > 0;
    }

    private static NonRaisingStep JudgeRaise(CilInstruction ins, bool allowHost, out MethodDefinition? callee)
    {
        callee = null;
        if (ins.OpCode.Code is CilCode.Call or CilCode.Callvirt)
        {
            if (ins.Operand is MethodDefinition definition)
            {
                callee = definition;

                return NonRaisingStep.Call;
            }

            return allowHost && IsNonRaisingHostMember(ins.Operand as IMethodDescriptor) ? NonRaisingStep.Quiet : NonRaisingStep.Loud;
        }

        return ins.OpCode.Code is CilCode.Calli
            or CilCode.Newobj or CilCode.Newarr or CilCode.Throw or CilCode.Rethrow
            or CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un
            or CilCode.Castclass or CilCode.Unbox or CilCode.Unbox_Any
            or CilCode.Ldelem or CilCode.Stelem or CilCode.Ldlen
            ? NonRaisingStep.Loud
            : NonRaisingStep.Quiet;
    }

    private bool CannotRaiseInFilter(IMethodDescriptor? callee)
    {
        return callee is MethodDefinition definition ? _noRaiseInFilter.Contains(definition) : IsNonRaisingHostMember(callee);
    }

    private static bool IsNonRaisingHostMember(IMethodDescriptor? callee)
    {
        if (callee?.DeclaringType is not { } owner || callee.Name is null) return false;
        if (!NonRaisingHostMembers.Any(one => owner.IsTypeOf("System", one.Type) && callee.Name == one.Member)) return false;
        if (callee.Signature is not { } signature) return false;

        return signature.ParameterTypes.All(parameter => CorLibScalars.ElementTypeOf(parameter) is
            ElementType.String or ElementType.I4 or ElementType.I8 or ElementType.Boolean or ElementType.Char);
    }

    private bool EndsFinally(Block block)
    {
        foreach (var ins in BlockInstructions.Of(block))
            if (ins.OpCode.Code == CilCode.Endfinally)
                return true;

        return false;
    }

    private bool ContainsTry(HashSet<Block> island)
    {
        foreach (var region in _cfg.ExceptionHandlers)
        {
            var inside = false;
            var outside = false;
            foreach (var block in region.ProtectedBlocks)
            {
                if (island.Contains(block)) inside = true;
                else outside = true;
            }

            if (inside && !island.IsSubsetOf(region.ProtectedBlocks)) return true;
            if (inside && !outside) return true;
        }

        return false;
    }

    private void ValidateFinallyShape(EhHandler handler)
    {
        // A finally must be an island. An edge into it would run it without the return cell set and an edge out would
        // skip its return.
        var island = new HashSet<Block>(handler.HandlerBlocks);

        // A finally run during the search may raise only if the raise abandons the walk. A second search would
        // overwrite the position and fault registers of the walk.
        if (!_raisesInsideFinallys && ContainsTry(island))
        {
            SortedSet<string> raises = new(StringComparer.Ordinal);
            foreach (var handlerBlock in handler.HandlerBlocks)
                raises.UnionWith(CouldRaise(handlerBlock, island));

            if (raises.Count > 0)
                throw new UnsupportedIlException(null,
                    $"A finally containing {string.Join(", ", raises)} could raise while the unwinder is running it "
                    + "and lose the exception being propagated. The CFG backend falls back.");
        }

        foreach (var handlerBlock in handler.HandlerBlocks)
        {
            foreach (var successor in handlerBlock.Successors)
                if (!island.Contains(successor))
                    throw new UnsupportedIlException(null,
                        "A finally block with an edge out of the handler is not supported by the CFG "
                        + "backend: the subroutine returns through its finally-return cell and never by "
                        + "falling into the method around it.");

            foreach (var predecessor in handlerBlock.Predecessors)
                if (!island.Contains(predecessor))
                    throw new UnsupportedIlException(null,
                        "A finally block Echo did not lift as a disconnected island is not yet supported "
                        + "by the CFG backend.");
        }

        var sawEndfinally = false;
        foreach (var handlerBlock in handler.HandlerBlocks)
        foreach (var ins in BlockInstructions.Of(handlerBlock))
        {
            if (ins.OpCode.Code is CilCode.Leave or CilCode.Leave_S)
                throw new UnsupportedIlException(null,
                    "A finally containing a leave (a nested non-local exit) is not yet supported by the CFG backend.");
            if (ins.OpCode.Code == CilCode.Endfinally)
                sawEndfinally = true;
        }

        if (!sawEndfinally)
            throw new UnsupportedIlException(null,
                "A finally block not terminated by endfinally is not supported by the CFG backend.");
    }

    private void ValidateFilterShape(EhHandler handler)
    {
        if (handler.FilterBlocks is not { Count: > 0 } filterBlocks)
            throw new UnsupportedIlException(null,
                "A filtered clause with no filter expression is not a shape this backend can decide.");

        foreach (var block in filterBlocks)
        foreach (var ins in BlockInstructions.Of(block))
        {
            var raises = ins.OpCode.Code is CilCode.Newobj or CilCode.Calli or CilCode.Throw or CilCode.Rethrow
                or CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un;
            var calls = ins.OpCode.Code is CilCode.Call or CilCode.Callvirt
                        && !CannotRaiseInFilter(ins.Operand as IMethodDescriptor);
            if (raises || calls)
                throw new UnsupportedIlException(null,
                    $"A filter predicate containing {ins.OpCode.Code} could raise and the CFG backend falls back. .NET "
                    + "swallows an exception a filter raises and reads the filter as having declined but this search "
                    + "cannot do that.");
        }
    }

    private static IReadOnlyList<SsaVariable> FinallyTouchedLocals(EchoCfg cfg, SsaContext ssa)
    {
        var finallyBlocks = new HashSet<Block>();
        foreach (var region in cfg.ExceptionHandlers)
        foreach (var handler in region.Handlers)
            if (handler.Kind == HandlerKind.Finally)
                foreach (var b in handler.HandlerBlocks)
                    finallyBlocks.Add(b);
        if (finallyBlocks.Count == 0)
            return [];

        var touched = new HashSet<SsaVariable>();
        // A merge touches nothing by itself. The instructions that read it are counted below.
        foreach (var v in ssa.Definitions)
            if (!v.IsPhi && finallyBlocks.Contains(v.DefBlock))
                touched.Add(v.Variable);
        foreach (var fb in finallyBlocks)
        foreach (var ins in BlockInstructions.Of(fb))
            if (ssa.ReachingDefinition(ins) is { } rd)
                touched.Add(rd.Variable);

        return [.. touched.OrderBy(v => v.IsParameter).ThenBy(v => v.Index)];
    }

    private static IReadOnlyList<SsaVariable> HandlerTouchedLocals(EchoCfg cfg, SsaContext ssa, bool receivers)
    {
        var touched = new HashSet<SsaVariable>(FinallyTouchedLocals(cfg, ssa));
        if (receivers) touched.UnionWith(ReceiverSharedLocals(cfg, ssa));

        return [.. touched.OrderBy(v => v.IsParameter).ThenBy(v => v.Index)];
    }

    private static IEnumerable<SsaVariable> ReceiverSharedLocals(EchoCfg cfg, SsaContext ssa)
    {
        foreach (var region in cfg.ExceptionHandlers)
        {
            var written = new HashSet<SsaVariable>();
            var guarded = new HashSet<Block>(region.ProtectedBlocks);
            foreach (var v in ssa.Definitions)
                if (!v.IsPhi && !v.IsEntry && guarded.Contains(v.DefBlock))
                    written.Add(v.Variable);

            foreach (var handler in region.Handlers)
            {
                if (handler.Kind is not (HandlerKind.Catch or HandlerKind.Filter)) continue;

                var wrote = written;
                if (handler.FilterBlocks is { } filterBlocks)
                {
                    var filtered = new HashSet<Block>(filterBlocks);
                    wrote = [.. written];
                    foreach (var v in ssa.Definitions)
                        if (!v.IsPhi && !v.IsEntry && filtered.Contains(v.DefBlock))
                            wrote.Add(v.Variable);
                }

                foreach (var block in BlockReachability.Forward(handler.HandlerBlocks.Concat(handler.FilterBlocks ?? [])))
                foreach (var ins in BlockInstructions.Of(block))
                    if (ssa.ReachingDefinition(ins) is { } read && wrote.Contains(read.Variable))
                        yield return read.Variable;
            }
        }
    }

    internal static (int CatchDescriptors, int FinallyLocals, bool RunsFilters) EhFrameSizing(
        EchoCfg cfg, SsaContext ssa, bool receiversReadTheFrame)
    {
        var catchCount = 0;
        var runsFilters = false;
        foreach (var region in cfg.ExceptionHandlers)
        foreach (var handler in region.Handlers)
            if (handler.Kind is HandlerKind.Catch or HandlerKind.Filter or HandlerKind.Finally)
            {
                catchCount++;
                runsFilters |= handler.Kind == HandlerKind.Filter;
            }

        return (catchCount, HandlerTouchedLocals(cfg, ssa, receiversReadTheFrame).Count, runsFilters);
    }

    /// <summary>Returns the finally locals. <see cref="BlockLowerer" /> keeps every write to one as a store.</summary>
    internal static IReadOnlySet<SsaVariable> FinallyMemoryLocals(EchoCfg cfg, SsaContext ssa)
    {
        return new HashSet<SsaVariable>(FinallyTouchedLocals(cfg, ssa));
    }

    internal static IReadOnlySet<SsaVariable> HandlerMemoryLocals(EchoCfg cfg, SsaContext ssa, bool receivers)
    {
        return new HashSet<SsaVariable>(HandlerTouchedLocals(cfg, ssa, receivers));
    }

    private byte FindFreeRegister(string use, bool isProtocolAllowed = true)
    {
        // An argument may be read from the register it arrives in long after the prologue.
        HashSet<byte> taken = [.. _allocation.Registers.Values, .. _arrivalRegisters];

        // The entry method names no arrivals because the host stores its arguments in place.
        if (_isEntryMethod)
            foreach (var argument in _convention.Arguments)
                if (argument.Kind == LocationKind.Register)
                    taken.Add(argument.Register);

        foreach (var register in _gen.Registers.Allocatable)
            if (!taken.Contains(register) && (isProtocolAllowed || !_gen.Registers.IsProtocol(register)))
                return register;

        throw new UnsupportedIlException(null, $"No register is free for {use}. The CFG backend falls back.");
    }

    /// <summary>Computes the slot of the descriptor that each one passes to when it does not match.</summary>
    public static IReadOnlyList<int> ComputeEnclosingSlots(IReadOnlyList<EhRegion> regions)
    {
        var firstSlot = new int[regions.Count];
        Dictionary<EhRegion, int> indexOf = new(ReferenceEqualityComparer.Instance);
        var total = 0;
        for (var r = 0; r < regions.Count; r++)
        {
            indexOf[regions[r]] = r;
            firstSlot[r] = total;
            total += regions[r].Handlers.Count;
        }

        var enclosing = new int[total];
        for (var r = 0; r < regions.Count; r++)
        {
            var above = regions[r].Parent;
            while (above is not null && !indexOf.ContainsKey(above))
                above = above.Parent;

            var parent = above is null ? -1 : indexOf[above];

            // Clauses are chained in source order to make the first match win as in .NET. The last links to the first
            // clause of the enclosing region or -1.
            var parentLink = parent >= 0 ? firstSlot[parent] : -1;
            var lastHandler = regions[r].Handlers.Count - 1;
            for (var h = 0; h < regions[r].Handlers.Count; h++)
            {
                var slot = firstSlot[r] + h;
                enclosing[slot] = h == lastHandler ? parentLink : slot + 1;
            }
        }

        return enclosing;
    }

    private long CatchMaskOf(string? catchTypeName)
    {
        if (_exceptionTypes is { } table && table.TryCatchMask(catchTypeName, out var mask))
            return mask;

        throw new UnsupportedIlException(null,
            $"The unified CFG backend cannot match a catch of '{catchTypeName ?? "<null>"}' to any raise this program makes.");
    }

    private IReadOnlyList<(Block Handler, int PlaceholderIndex)> EmitEnterProtected()
    {
        if (_ehFrame is not { } frame)
            return [];

        _gen.BeginCfgEh(frame.ExceptionKeyOffset, frame.ActiveHandlerOffset, frame.ExceptionObjectOffset,
            ExceptionMask.DivideByZero(_seed));
        return UnifiedUnwinder.EmitEnterProtected(_gen, frame, FindFreeRegister("writing the handler table"));
    }

    private void EmitUnwinder(IReadOnlyList<(Block Handler, int PlaceholderIndex)> handlerAddressSites)
    {
        // A method with only finally regions needs no unwinder because compiled calls run every finally.
        if (_ehFrame is not { Handlers.Count: > 0 } frame)
            return;

        foreach (var (handler, placeholderIndex) in handlerAddressSites)
            _gen.CfgResolveCodeAddress(placeholderIndex, _blockStart[handler]);

        var transfer = FindFreeRegister("the unwinder's jump to a handler", false);
        var unwinderStart = _programRunsFilters
            ? UnifiedUnwinder.EmitTwoPassUnwinder(_gen, frame, transfer)
            : UnifiedUnwinder.EmitUnwinder(_gen, frame, transfer);
        foreach (var raiseJump in _gen.CfgRaiseJumps)
            _gen.PatchTarget(raiseJump, unwinderStart);
    }

    private void EmitHostCallFinallys(Block pred, Block succ)
    {
        if (_finallyRegions.Count == 0)
            return;

        List<(HashSet<Block> Protected, Block Entry, int Size)> crossed =
        [
            .. _finallyRegions.Where(f => f.Protected.Contains(pred) && !f.Protected.Contains(succ))
                .OrderBy(f => f.Size)
        ];
        if (crossed.Count == 0)
            return;

        // A critical edge would split the order of the finally and the copies across two blocks.
        if (_splits.ContainsKey((pred, succ)))
            throw new UnsupportedIlException(null,
                $"The edge IL_{pred.Offset:X4} to IL_{succ.Offset:X4} from a finally to a host call is also a critical "
                + "edge. The CFG backend falls back because it cannot reorder the finally against the split copies.");

        var frame = _ehFrame!;
        foreach (var (_, entry, _) in crossed)
        {
            var resumePlaceholder = _gen.EmitPlaceholderImmediate(_finallyTransferReg);
            _gen.EmitStore(_gen.Registers.FramePointer, frame.FinallyReturnOffset, _finallyTransferReg);
            _pending.Add(new PendingJump(_gen.EmitUnconditionalJump(Operand.TargetAddr(-1)), entry, null));
            _gen.CfgResolveCodeAddress(resumePlaceholder, _gen.CodeCount);
        }
    }

    private void EmitEndFilter(byte verdict)
    {
        var frame = _ehFrame!;
        _gen.EmitStore(_gen.Registers.FramePointer, frame.FilterVerdictOffset, verdict);
        _gen.ResetScratch();
        var resume = _gen.Scratch();
        _gen.LoadSafe(resume, _gen.Registers.FramePointer, frame.FilterReturnOffset);
        _gen.EmitUnconditionalJump(Operand.TargetReg(resume));
    }

    private void EmitEndFinally()
    {
        var frame = _ehFrame!;
        _gen.ResetScratch();
        _gen.LoadSafe(_finallyTransferReg, _gen.Registers.FramePointer, frame.FinallyReturnOffset);
        _gen.EmitUnconditionalJump(Operand.TargetReg(_finallyTransferReg));
    }
}
