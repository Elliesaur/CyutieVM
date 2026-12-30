using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Lowering.Terminators;
using CyutieVM.Core.Select.Phi;
using CyutieVM.Core.Select.Registers;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

/// <summary>Compiles a whole method with real control flow into one <see cref="GeneratedCode" />.</summary>
internal sealed partial class CfgCodeGenerator
{
    private static readonly IReadOnlyDictionary<BranchSense, BranchPlan> Plans =
        BranchSupport.Of(MachineInstructionSet.Definition);

    private readonly Dictionary<Block, HashSet<byte>> _arrivalHolds = [];

    private readonly HashSet<byte> _arrivalRegisters = [];

    private readonly IReadOnlyDictionary<Block, BlockCode> _blockCodes;

    private readonly Dictionary<Block, int> _blockProtectingDesc = [];

    private readonly Dictionary<Block, int> _blockStart = [];

    private readonly EchoCfg _cfg;
    private readonly CallConvention _convention;
    private readonly ICostModel _costs;

    private readonly ExceptionTypeTable? _exceptionTypes;

    private readonly Extractor _extractor;
    private readonly ExtractionPolicy _extraction;
    private readonly HardeningContext? _hardening;
    private readonly int _dispersal;

    private readonly HashSet<Block> _filterBlocks = [];

    private readonly HashSet<Block> _finallyBlocks = [];

    private readonly HashSet<Block> _finallyReturns = [];

    private readonly List<(HashSet<Block> Protected, Block Entry, int Size)> _finallyRegions = [];

    private static readonly (string Type, string Member)[] NonRaisingHostMembers =
    [
        ("Console", "WriteLine"),
        ("Console", "Write"),
        ("String", "Concat"),
        ("String", "get_Length"),
        ("Int32", "ToString"),
        ("Exception", "get_Message")
    ];

    private readonly CodeGenerator _gen = new();
    private readonly HashSet<Block> _handlerEntries = [];
    private readonly bool _isEntryMethod;

    private readonly List<PendingJump> _pending = [];

    private readonly bool _programRunsFilters;
    private readonly bool _receiversReadTheFrame;

    private readonly bool _raisesInsideFinallys;
    private readonly Scheduler _scheduler = new();
    private readonly TerminatorReader _terminators;

    private readonly ulong _seed;
    private readonly Dictionary<(Block, Block), SplitBlock> _splits = [];
    private readonly SsaContext _ssa;

    private readonly IReadOnlyList<int> _zeroInitializedCells;

    private GlobalRegisterAllocation _allocation;

    private EhFrame? _ehFrame;

    private Block? _entryBlock;

    private byte _finallyTransferReg;

    private readonly Func<int, MethodDefinition?>? _bodyOfIndex;

    private readonly NonRaisingMethods _noRaise;

    private readonly NonRaisingMethods _noRaiseInFilter;

    private readonly string _named;

    private CfgCodeGenerator(
        LoweredMethod lowered,
        GlobalRegisterAllocation allocation,
        FrameLayout frame,
        bool isEntryMethod,
        CompileContext context,
        bool disableChecks)
    {
        var convention = frame.AllocationConvention;
        _zeroInitializedCells = frame.ZeroInitializedCells;
        _exceptionTypes = context.ExceptionTypes;
        _cfg = lowered.Cfg;
        _ssa = lowered.Ssa;
        _terminators = new TerminatorReader(lowered.Ssa);
        _blockCodes = lowered.BlockCodes;
        _bodyOfIndex = context.BodyAt;
        _noRaise = context.NonRaising;
        _noRaiseInFilter = context.NonRaisingInFilter;
        _named = context.Method?.FullName ?? $"program {context.MethodProgramIndex}";
        _allocation = allocation;
        _convention = convention;
        _isEntryMethod = isEntryMethod;
        _seed = context.Seed;
        _programRunsFilters = context.ProgramRunsFilters;
        _raisesInsideFinallys = context.Engine.Accepts.RaiseInFinally;
        _extraction = context.Extraction;
        _hardening = context.Hardening;
        _dispersal = context.Dispersal;
        _costs = EncodingCostModel.For(context.SetEncoding, context.Engine.Prices);
        _receiversReadTheFrame = context.Engine.Accepts.CatchReadsFrame;
        _extractor = new Extractor(_costs, _extraction, _hardening);
        _gen.BeginCfgMethod(convention, isEntryMethod, context, disableChecks);
        _allocation = allocation;
        // This must come first because it moves the parameters a finally shares out of their registers.
        BuildExceptionFrame();
        RecordArgumentArrivals(convention, isEntryMethod, context);
        if (_finallyRegions.Count > 0) _finallyTransferReg = FindFreeRegister("the return from a finally");
    }

    public static GeneratedCode Generate(
        LoweredMethod lowered,
        GlobalRegisterAllocation allocation,
        FrameLayout frame,
        bool isEntryMethod,
        CompileContext? context = null,
        bool disableChecks = false)
    {
        var self = new CfgCodeGenerator(
            lowered, allocation, frame, isEntryMethod, context ?? CompileContext.Empty, disableChecks);

        return self.Run(lowered.Order);
    }

    private GeneratedCode Run(IReadOnlyList<Block> blockOrder)
    {
        // Handler entries have no predecessors and must not count as the method's entry.
        var entry = _cfg.Blocks.SingleOrDefault(b => b.Predecessors.Count == 0 && !_handlerEntries.Contains(b))
                    ?? throw new UnsupportedIlException(null,
                        "The CFG has no single entry block (no predecessor-free block).");
        _entryBlock = entry;

        foreach (var (from, to) in PhiResolver.CriticalEdges(_cfg))
            _splits[(from, to)] = new SplitBlock { From = from, To = to };

        var layout = new List<Block> { entry };
        foreach (var b in blockOrder)
            if (!ReferenceEquals(b, entry))
                layout.Add(b);

        _gen.EmitCfgPrologue();

        // The handler table is written and divide-by-zero armed before any block runs.
        var handlerAddressSites = EmitEnterProtected();

        // A finally that reads a local before any store must see zero as in .NET.
        if (_ehFrame is { FinallyLocalCount: > 0 } ehZero)
            for (var i = 0; i < ehZero.FinallyLocalCount; i++)
                _gen.EmitStore(_gen.Registers.FramePointer, ehZero.FinallyLocalOffset(i), _gen.Registers.Zero);

        // Memory lowered locals are zeroed here to happen once even with several blocks that have no predecessor.
        foreach (var offset in _zeroInitializedCells)
            _gen.EmitStore(_gen.Registers.FramePointer, offset, _gen.Registers.Zero);

        // Must follow the zeroing that writes the same cell as a parameter shared with a handler.
        EmitFrameParamLoads();

        // The start of every region the fetch can enter. The runtime uses them to find the region of the program
        // counter.
        List<int> regionStarts = [0];

        foreach (var b in layout)
        {
            regionStarts.Add(_gen.CodeCount);
            _blockStart[b] = _gen.CodeCount;
            // Outside every protected region a divide by zero traps.
            _gen.SetCfgProtectingDescriptor(_blockProtectingDesc.TryGetValue(b, out var descOffset)
                ? descOffset
                : null);
            EmitBlock(b);
        }

        foreach (var split in _splits.Values)
        {
            regionStarts.Add(_gen.CodeCount);
            split.Start = _gen.CodeCount;
            EmitEdgeCopies(split.From, split.To);
            _pending.Add(new PendingJump(
                _gen.EmitUnconditionalEdge(
                    Operand.TargetAddr(-1),
                    FreeAcross(split.From, split.To),
                    MaskedAcross(split.From, split.To, true)),
                split.To, null));
        }

        regionStarts.Add(_gen.CodeCount);
        EmitUnwinder(handlerAddressSites);

        foreach (var pj in _pending)
            _gen.PatchTarget(pj.JumpIndex, pj.Block is { } b ? _blockStart[b] : pj.Split!.Start);

        return _gen.FinishCfg([.. regionStarts, .. _copyStarts]);
    }

    private void RecordArgumentArrivals(
        CallConvention convention, bool isEntryMethod, CompileContext context)
    {
        // The host stores the entry arguments in R(i+1) and ForbiddenRegisters protects them.
        if (isEntryMethod) return;

        // The allocator pins these parameters to the register they arrive in and tracks how long they live.
        var pinned = new HashSet<int>();
        foreach (var v in _ssa.Definitions)
            if (v.IsEntry && v.Variable.IsParameter && _allocation.Registers.ContainsKey(v))
                pinned.Add(GetFlatSlot(v.Variable.Index));

        // Use the method's own count. The count of the convention is the largest of any method that shares it.
        var slots = _cfg.MethodBody.Owner is { } owner
            ? FlatArgumentSlots.ReceivedCount(owner)
            : context.ArgumentSlotsOf?.Invoke(convention.MethodId) ?? convention.Arguments.Count;
        for (var slot = 0; slot < slots && slot < convention.Arguments.Count; slot++)
        {
            if (convention.Arguments[slot] is not { Kind: LocationKind.Register } arrival) continue;

            _arrivalRegisters.Add(arrival.Register);

            if (pinned.Contains(slot)) continue;

            foreach (var block in BlockReachability.Backward(_cfg, GetSlotReaders(slot)))
            {
                if (!_arrivalHolds.TryGetValue(block, out var held))
                    _arrivalHolds[block] = held = [];
                held.Add(arrival.Register);
            }
        }
    }

    private IReadOnlyCollection<Block> GetSlotReaders(int slot)
    {
        var readers = new HashSet<Block>();
        foreach (var (block, code) in _blockCodes)
        foreach (var (_, nodes) in code.Graph.Classes())
        foreach (var node in nodes)
            if (node.Op == ENodeOp.Param && node.Aux == slot)
            {
                readers.Add(block);
                break;
            }

        return readers;
    }

    private void EmitFrameParamLoads()
    {
        if (_isEntryMethod)
            return;

        var loads = new List<(int Offset, byte? HomeRegister, int? HomeSlot)>();
        List<(byte Arrival, int Slot)> stores = [];
        foreach (var v in _ssa.Definitions)
        {
            if (!v.IsEntry || !v.Variable.IsParameter)
                continue;
            var argSlot = GetFlatSlot(v.Variable.Index);
            if (argSlot >= _convention.Arguments.Count)
                throw new UnsupportedIlException(null,
                    $"Method parameter {v.Variable.Index} maps to flat slot {argSlot} past the convention's "
                    + $"{_convention.Arguments.Count} argument slots. The CFG backend targets bounded methods and "
                    + "falls back when a parameter would be dropped.");
            var loc = _convention.Arguments[argSlot];
            if (loc.Kind != LocationKind.FrameSlot)
            {
                // A parameter shared with a handler lives in a frame cell.
                if (loc.Kind == LocationKind.Register && _allocation.SpillSlots.TryGetValue(v, out var shared))
                    stores.Add((loc.Register, shared));

                continue;
            }

            if (_allocation.Registers.TryGetValue(v, out var reg))
                loads.Add((loc.Offset, reg, null));
            else if (_allocation.SpillSlots.TryGetValue(v, out var slot))
                loads.Add((loc.Offset, null, slot));
            // A frame slot parameter with no home is never read.
        }

        _gen.EmitCfgArrivalStores(stores);
        _gen.EmitCfgFrameParamLoads(loads, _arrivalRegisters);
    }

    private int GetFlatSlot(int signatureIndex)
    {
        if (signatureIndex < 0) return 0;
        var slots = _allocation.ParameterSlots;
        return slots is not null && signatureIndex < slots.Count ? slots[signatureIndex] : signatureIndex;
    }

    private void EmitBlock(Block block)
    {
        var bc = _blockCodes[block];
        bc.Graph.Rebuild();

        if (EmitDispersed(block, bc)) return;

        EmitPlanned(block, bc, Plan(block, bc, 0));
    }

    private void EmitPlanned(Block block, BlockCode bc, BlockPlan plan)
    {
        var (choices, conditional, sw, bodyOutputs, bodySchedule, condSchedule,
            conditionCompareShared, sharedConditionNode, allNodes, registers, spillSlots) = plan;
        var successors = block.Successors;

        // An external host call clobbers no value register.
        _gen.SetCfgCallPreserves(
            ComputeCallPreserves(block, bc, allNodes, choices, registers, bodyOutputs, sharedConditionNode));

        _gen.BeginCfgBlock(choices, registers, spillSlots, BlockScratchFloor(block, sw));
        _gen.SetCfgInFilter(_filterBlocks.Contains(block));

        foreach (var node in bodySchedule)
            _gen.EmitCfgNode(node);

        EmitOutputHoming(bc, choices, registers, spillSlots, bodyOutputs);

        // A block that ends a finally handler has no successor. This must come before the dispatch on successor count.
        if (_finallyReturns.Contains(block))
        {
            EmitEndFinally();
            return;
        }

        // A filter block that ends the predicate has no successor and leaves the verdict as its value.
        if (_filterBlocks.Contains(block) && bc.ReturnValue is { } verdict)
        {
            var verdictLocation = GetClassLocation(bc, choices, registers, spillSlots, verdict);
            byte verdictRegister;
            if (verdictLocation.IsRegister)
            {
                verdictRegister = (byte)verdictLocation.Index;
            }
            else
            {
                _gen.ResetScratch();
                verdictRegister = _gen.Scratch();
                _gen.CfgLoadSlot(verdictRegister, verdictLocation.Index);
            }

            EmitEndFilter(verdictRegister);
            return;
        }

        // A tail transfer has no successor. This must come before the dispatch on successor count.
        if (bc.Terminator is BlockTerminator.Transfers(var transfer))
        {
            var argumentHomes = new ValueHome[transfer.Arguments.Count];
            for (var i = 0; i < transfer.Arguments.Count; i++)
            {
                var home = GetClassLocation(bc, choices, registers, spillSlots, transfer.Arguments[i]);
                argumentHomes[i] = new ValueHome(home.IsRegister, home.Index);
            }

            _gen.EmitTailTransfer(transfer.CalleeIndex, argumentHomes);
            return;
        }

        // A raising block must be checked first or it would be taken for a returning block.
        if (bc.Terminator is BlockTerminator.Raises or BlockTerminator.Rethrows)
        {
            byte? raisedRegister = null;
            if (bc.RaiseValue is { } raisedValue)
            {
                var raisedLocation = GetClassLocation(bc, choices, registers, spillSlots, raisedValue);
                if (raisedLocation.IsRegister)
                {
                    raisedRegister = (byte)raisedLocation.Index;
                }
                else
                {
                    _gen.ResetScratch();
                    var loaded = _gen.Scratch();
                    _gen.CfgLoadSlot(loaded, raisedLocation.Index);
                    raisedRegister = loaded;
                }
            }

            byte? maskRegister = null;
            if (bc.RaiseMaskValue is { } storedMask)
            {
                var maskLocation = GetClassLocation(bc, choices, registers, spillSlots, storedMask);
                if (maskLocation.IsRegister)
                {
                    maskRegister = (byte)maskLocation.Index;
                }
                else
                {
                    var loaded = _gen.Scratch();
                    _gen.CfgLoadSlot(loaded, maskLocation.Index);
                    maskRegister = loaded;
                }
            }

            _gen.EmitCfgRaiseTerminator(bc.RaiseMask, raisedRegister, maskRegister);
        }
        else if (successors.Count == 0)
        {
            EmitReturnTerminator(bc, choices, registers, spillSlots);
        }
        else if (successors.Count == 1)
        {
            EmitTransition(block, successors[0]);
        }
        else if (conditional is not null)
        {
            if (conditional.Compare is not { } compare)
            {
                EmitValueConditional(block, conditional);
            }
            else if (conditionCompareShared)
            {
                EmitConditionalFromValue(block, conditional, bc, choices, registers, spillSlots);
            }
            else
            {
                foreach (var node in condSchedule)
                    _gen.EmitCfgNode(node);
                EmitConditional(block, conditional, compare);
            }
        }
        else if (sw is not null)
        {
            EmitSwitch(block, sw);
        }
        else
        {
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4} has {successors.Count} successors. The CFG backend supports only ret, "
                + "unconditional, two-way conditional and switch terminators.");
        }
    }

    private void EmitTransition(Block pred, Block succ)
    {
        EmitHostCallFinallys(pred, succ);
        EmitEdge(pred, succ);
        RecordJump(
            _gen.EmitUnconditionalEdge(
                Operand.TargetAddr(-1), FreeAcross(pred, succ),
                MaskedAcross(pred, succ, !_splits.ContainsKey((pred, succ)))),
            pred, succ);
    }

    private void EmitOutputHoming(
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyDictionary<ENode, int> spillSlots,
        List<(SsaValue Value, EClassId Class)> bodyOutputs)
    {
        var copies = new List<(CopyLoc Dst, CopyLoc Src)>();
        Dictionary<CopyLoc, (SsaValue Value, int At)> writers = [];
        foreach (var (w, c) in bodyOutputs)
        {
            if (HomeOf(w) is not { } dst)
                continue;

            var source = GetClassLocation(bc, choices, registers, spillSlots, c);
            if (writers.TryGetValue(dst, out var already))
            {
                // A local that a handler reads has one cell. Only its last version is copied there because
                // BlockRoots.Homed is in definition order.
                if (!already.Value.Variable.Equals(w.Variable))
                    throw new UnsupportedIlException(null,
                        $"This block homes both {already.Value} and {w} in {dst} and one parallel copy step would "
                        + "write it twice. The CFG backend falls back.");

                copies[already.At] = (dst, source);
                writers[dst] = (w, already.At);

                continue;
            }

            writers[dst] = (w, copies.Count);
            copies.Add((dst, source));
        }

        EmitCopies(copies);
    }

    private void EmitReturnTerminator(
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyDictionary<ENode, int> spillSlots)
    {
        if (bc.ReturnValue is not { } rv)
            throw new UnsupportedIlException(null, "A terminal block (no successors) has no return value.");

        var loc = GetClassLocation(bc, choices, registers, spillSlots, rv);
        byte resultReg;
        if (loc.IsRegister)
        {
            resultReg = (byte)loc.Index;
        }
        else
        {
            _gen.ResetScratch();
            resultReg = _gen.Scratch();
            _gen.CfgLoadSlot(resultReg, loc.Index);
        }

        _gen.EmitCfgReturn(resultReg);
    }

    private void EmitConditional(Block block, ConditionalTerminator cond, ComparedValues compare)
    {
        ApplyPlan(block, PlanFor(compare.Sense), cond.WhenTrue, cond.WhenFalse);
    }

    private BranchPlan PlanFor(BranchSense sense)
    {
        var plans = _gen.Plans ?? Plans;

        return plans.TryGetValue(sense, out var plan)
            ? plan
            : throw new UnsupportedIlException(null,
                $"This build's jumps cannot decide a branch taken on {BranchSenses.NameOf(sense)}.");
    }

    private void ApplyPlan(Block block, BranchPlan plan, Block whenTrue, Block whenFalse)
    {
        List<(int Jump, BranchArm Arm)> jumps = [];
        foreach (var step in plan.Steps) jumps.Add((_gen.EmitCondJump(step.Jump), step.Arm));

        var fallStart = _gen.CodeCount;
        EmitTransition(block, plan.Fall == BranchArm.WhenTrue ? whenTrue : whenFalse);

        var otherStart = _gen.CodeCount;
        EmitTransition(block, plan.Fall == BranchArm.WhenTrue ? whenFalse : whenTrue);

        foreach (var (jump, arm) in jumps)
            _gen.PatchTarget(jump, arm == plan.Fall ? fallStart : otherStart);
    }

    private void EmitConditionalFromValue(
        Block block,
        ConditionalTerminator cond,
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyDictionary<ENode, int> spillSlots)
    {
        if (cond.Condition is not { } conditionValue || !bc.Outputs.TryGetValue(conditionValue, out var conditionClass))
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4}: a shared-compare conditional has no materialised condition value to "
                + $"re-test.");

        var conditionNode = choices[bc.Graph.Find(conditionClass)];

        byte conditionReg;
        if (registers.TryGetValue(conditionNode, out var reg))
        {
            conditionReg = reg;
        }
        else if (spillSlots.TryGetValue(conditionNode, out var slot))
        {
            _gen.ResetScratch();
            conditionReg = _gen.ReserveScratch();
            _gen.CfgLoadSlot(conditionReg, slot);
        }
        else
        {
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4}: the shared-compare condition value has no register or spill home.");
        }

        if (cond.Compare is not { } compare)
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4}: a shared-compare conditional has no comparison.");

        var held = BranchSenses.Of(choices[bc.Graph.Find(compare.Comparison)].Aux);

        _gen.EmitCfgCompareConst(conditionReg, 0);
        ApplyPlan(block,
            PlanFor(compare.Sense == held ? BranchSense.Greater : BranchSense.LessOrEqual),
            cond.WhenTrue, cond.WhenFalse);
    }

    private void EmitValueConditional(Block block, ConditionalTerminator cond)
    {
        if (cond.Condition is not { } conditionValue)
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4}: a value-tested conditional has no condition value.");

        var home = HomeOf(conditionValue)
                   ?? throw new UnsupportedIlException(null,
                       $"Block IL_{block.Offset:X4}: the branch condition has no allocated home.");

        var conditionReg = RegisterOf(home);
        _gen.EmitCfgCompareConst(conditionReg, 0);

        ApplyPlan(block, PlanFor(BranchSense.NotEqual), cond.WhenTrue, cond.WhenFalse);
    }

    private byte RegisterOf(CopyLoc home)
    {
        if (home.IsRegister) return (byte)home.Index;

        _gen.ResetScratch();
        var reg = _gen.ReserveScratch();
        _gen.CfgLoadSlot(reg, home.Index);
        return reg;
    }

    private IReadOnlySet<byte> BlockScratchFloor(Block block, SwitchTerminator? sw)
    {
        var forbidden = ForbiddenRegisters(block);
        if (sw is null || HomeOf(sw.Index) is not { IsRegister: true } home) return forbidden;

        return new HashSet<byte>(forbidden) { (byte)home.Index };
    }

    private void EmitSwitch(Block block, SwitchTerminator sw)
    {
        var indexLoc = HomeOf(sw.Index)
                       ?? throw new UnsupportedIlException(null,
                           $"Block IL_{block.Offset:X4}: the switch index has no allocated home.");

        var indexReg = RegisterOf(indexLoc);
        var plan = PlanFor(BranchSense.Equal);

        if (plan.Fall == BranchArm.WhenFalse)
            EmitTestChain(block, sw, indexReg, plan);
        else
            EmitCascadeToMatch(block, sw, indexReg, plan);
    }

    private void EmitTestChain(
        Block block, SwitchTerminator sw, byte indexReg, BranchPlan plan)
    {
        var matched = new List<(List<int> Jumps, Block Target)>(sw.CaseTargets.Count);
        for (var i = 0; i < sw.CaseTargets.Count; i++)
        {
            var (toCase, toNext) = EmitOneTest(indexReg, i, plan);

            foreach (var jump in toNext) _gen.PatchTarget(jump, _gen.CodeCount);
            matched.Add((toCase, sw.CaseTargets[i]));
        }

        // The last test falls through to the code right after the cascade. The default edge must go there.
        EmitTransition(block, sw.DefaultTarget);

        foreach (var (jumps, target) in matched)
        {
            foreach (var jump in jumps) _gen.PatchTarget(jump, _gen.CodeCount);
            EmitTransition(block, target);
        }
    }

    private void EmitCascadeToMatch(
        Block block, SwitchTerminator sw, byte indexReg, BranchPlan plan)
    {
        for (var i = 0; i < sw.CaseTargets.Count; i++)
        {
            var (toCase, toNext) = EmitOneTest(indexReg, i, plan);

            var matched = _gen.CodeCount;
            EmitTransition(block, sw.CaseTargets[i]);

            foreach (var jump in toCase) _gen.PatchTarget(jump, matched);
            foreach (var jump in toNext) _gen.PatchTarget(jump, _gen.CodeCount);
        }

        EmitTransition(block, sw.DefaultTarget);
    }

    private (List<int> ToCase, List<int> ToNext) EmitOneTest(byte indexReg, int position, BranchPlan plan)
    {
        _gen.ResetScratch();
        _gen.EmitCfgCompareConst(indexReg, position);

        List<int> toCase = [];
        List<int> toNext = [];
        foreach (var step in plan.Steps)
        {
            var jump = _gen.EmitCondJump(step.Jump);
            (step.Arm == BranchArm.WhenTrue ? toCase : toNext).Add(jump);
        }

        return (toCase, toNext);
    }

    private void RecordJump(int jumpIndex, Block pred, Block succ)
    {
        if (_splits.TryGetValue((pred, succ), out var split))
            _pending.Add(new PendingJump(jumpIndex, null, split));
        else
            _pending.Add(new PendingJump(jumpIndex, succ, null));
    }

    private void EmitEdge(Block pred, Block succ)
    {
        if (_splits.ContainsKey((pred, succ)))
            return;
        EmitEdgeCopies(pred, succ);
    }

    private void EmitEdgeCopies(Block pred, Block succ)
    {
        var copies = PhiResolver.EdgeCopies(pred, succ, _ssa);
        if (copies.Count == 0)
            return;

        var phys = new List<(CopyLoc Dst, CopyLoc Src)>(copies.Count);
        Dictionary<CopyLoc, SsaValue> writers = [];
        foreach (var copy in copies)
        {
            if (HomeOf(copy.Dst) is not { } dst)
                continue;
            if (HomeOf(copy.Src) is not { } src)
                throw new UnsupportedIlException(null,
                    $"Phi source {copy.Src} on edge IL_{pred.Offset:X4}->IL_{succ.Offset:X4} has no allocated home.");

            // One edge may write a home only once. Two phis that share a home cannot be emitted.
            if (writers.TryGetValue(dst, out var already))
                throw new UnsupportedIlException(null,
                    $"The edge from IL_{pred.Offset:X4} to IL_{succ.Offset:X4} writes the home {dst} for both "
                    + $"{already} and {copy.Dst} and one parallel copy step would write it twice. The CFG backend "
                    + "falls back.");

            writers[dst] = copy.Dst;
            phys.Add((dst, src));
        }

        EmitCopies(phys);
    }

    private void EmitCopies(IReadOnlyList<(CopyLoc Dst, CopyLoc Src)> copies)
    {
        if (copies.Count == 0)
            return;

        ParallelCopies.Emit(copies, new EdgeCopySink(this));
    }

    private void EmitLocCopy(CopyLoc dst, CopyLoc src)
    {
        if (dst == src)
            return;
        if (dst.IsRegister && src.IsRegister)
        {
            _gen.SafeMoveReg((byte)dst.Index, (byte)src.Index);
        }
        else if (dst.IsRegister)
        {
            _gen.CfgLoadSlot((byte)dst.Index, src.Index);
        }
        else if (src.IsRegister)
        {
            _gen.CfgStoreSlot(dst.Index, (byte)src.Index);
        }
        else
        {
            var t = _gen.Scratch();
            _gen.CfgLoadSlot(t, src.Index);
            _gen.CfgStoreSlot(dst.Index, t);
        }
    }

    private CopyLoc? HomeOf(SsaValue value)
    {
        if (_allocation.Registers.TryGetValue(value, out var reg)) return new CopyLoc(true, reg);
        if (_allocation.SpillSlots.TryGetValue(value, out var slot)) return new CopyLoc(false, slot);
        return null;
    }

    private CopyLoc GetClassLocation(
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyDictionary<ENode, int> spillSlots,
        EClassId eclass)
    {
        var node = choices[bc.Graph.Find(eclass)];
        if (registers.TryGetValue(node, out var reg)) return new CopyLoc(true, reg);
        if (spillSlots.TryGetValue(node, out var slot)) return new CopyLoc(false, slot);
        throw new UnsupportedIlException(null,
            $"Block output/return e-class {eclass} was left in no register or slot.");
    }

    private readonly record struct CopyLoc(bool IsRegister, int Index);

    private sealed class SplitBlock
    {
        public required Block From { get; init; }
        public required Block To { get; init; }
        public int Start { get; set; }
    }

    private sealed class EdgeCopySink : ICopySink<CopyLoc>
    {
        private readonly CfgCodeGenerator _owner;
        private bool _started;

        public EdgeCopySink(CfgCodeGenerator owner)
        {
            _owner = owner;
        }

        public void Copy(CopyLoc dst, CopyLoc src)
        {
            if (!_started)
            {
                _owner._gen.ResetScratch();
                _started = true;
            }

            _owner.EmitLocCopy(dst, src);
        }

        public CopyLoc Temp(int slot, CopyLoc like)
        {
            return new CopyLoc(false, _owner._allocation.PhiCopyTempSlot(slot));
        }

        public Exception Refusal(string message)
        {
            return new UnsupportedIlException(null,
                message + " The CFG backend falls back.");
        }
    }

    private readonly record struct PendingJump(int JumpIndex, Block? Block, SplitBlock? Split);
}
