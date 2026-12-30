using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Select.Registers;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using EClassId = CyutieVM.Core.EGraph.EClassId;
using ENode = CyutieVM.Core.EGraph.ENode;

namespace CyutieVM.Core.Select.Instructions;

// Drives one method's blocks through the generator.
internal sealed partial class CodeGenerator
{
    public GeneratedCode Generate(
        IReadOnlyList<ENode> schedule,
        RegisterAllocation allocation,
        IReadOnlyDictionary<EClassId, ENode> choices,
        CallConvention? ownConvention = null,
        bool isEntryMethod = true,
        CompileContext? context = null,
        bool disableChecks = false)
    {
        var compile = context ?? CompileContext.Empty;
        var seed = compile.Seed;
        _layout = compile.Registers;
        _memory = compile.Memory;
        _boundary = compile.Boundary;
        _opaqueEdges = compile.OpaqueEdges;
        _constantEncoder = compile.ConstantEncoder;
        ReadSet(compile);
        _code.Clear();
        _fixups.Clear();
        _methodAddresses.Clear();
        _registers = allocation.Registers;
        _spillSlots = allocation.SpillSlots;
        _preserveSlots = allocation.PreserveSlots;
        _savesAtCall = allocation.SavesAtCall;
        _liveReg.Clear();
        _nodeReserved.Clear();
        _choices = choices;
        _own = ownConvention;
        _seed = seed;
        _conventionIdOf = compile.ConventionIdOf ?? (static id => id);
        _pathValueOf = compile.PathValueOf;
        _pathMutationOf = compile.PathMutationOf;
        _argumentSlotsOf = compile.ArgumentSlotsOf ?? (static _ => CallConventionSelector.MaxArguments);
        _isEntryMethod = isEntryMethod;
        _framesAreRead = compile.Engine.Accepts.CollectorReadsFrames;
        _cfgTwoPass = compile.ProgramRunsFilters && ownConvention is not null;
        _cfgInFilter = false;
        _recordJumps.Clear();
        _replayJumps.Clear();
        _disableChecks = disableChecks;
        _haltJumpIndices.Clear();
        // A single graph method has no handlers but can still fault and propagate.
        _cfgEhActive = false;
        _cfgBlockProtectingDesc = -1;
        _cfgDivZeroMask = ExceptionMask.DivideByZero(seed);
        _cfgRaiseJumps.Clear();
        _propagateJumps.Clear();
        _cfgCodeAddresses.Clear();
        _cfgDispersedCopies.Clear();
        _cfgLocalDistances.Clear();
        _flagReads.Clear();
        _flagSetterIndex = -1;

        _usedRegisters =
            [.. _registers.Values, .. _layout.Reserved];
        if (ownConvention is not null && !isEntryMethod)
        {
            // The entry method skips its prologue and epilogue. Reserving those registers there would only starve its
            // scratch pool.
            foreach (var (reg, _) in ownConvention.CalleeSaved)
                _usedRegisters.Add(reg);
            if (ownConvention.ReturnValue.Kind == LocationKind.Register)
                _usedRegisters.Add(ownConvention.ReturnValue.Register);
        }

        // Scratch must never use these registers. The pool is reset to this set before each node.
        _baseUsed = [.. _usedRegisters];
        _nextScratchCandidate = 1;

        var maxAssigned = 2;
        foreach (var reg in _registers.Values)
            maxAssigned = Math.Max(maxAssigned, reg);
        _nextScratchPacked = maxAssigned + 1;

        EmitCfgPrologue();

        foreach (var node in schedule)
            EmitCfgNode(node);

        ResetScratch();
        EmitReturn(schedule);

        return FinishCfg([0]);
    }

    private void EmitSelectOnCompare(ENode node)
    {
        var cond = _choices[node.Children[0]];
        if (cond.Op != ENodeOp.Cmp)
            throw new NotSupportedException($"A select on a comparison requires a compare condition (got {cond.Op}).");

        var dst = Reg(node);
        var thenReg = RegOf(node.Children[1]);
        var elseReg = RegOf(node.Children[2]);

        // A flag lives for one instruction only. The flags are set again unless the compare was the last instruction.
        if (_flagSetterIndex != _code.Count - 1)
            EmitOrdering(RegOf(cond.Children[0]), RegOf(cond.Children[1]), cond.Aux);

        switch (cond.Aux)
        {
            case CmpKind.Equal: EmitSelectEqual(dst, thenReg, elseReg); break;
            case CmpKind.Less: EmitSelectOn(BranchSense.Less, dst, thenReg, elseReg); break;
            case CmpKind.Greater: EmitSelectOn(BranchSense.LessOrEqual, dst, elseReg, thenReg); break;
            default: throw new NotSupportedException($"Compare selector {cond.Aux} is not supported.");
        }
    }

    private void ReadSet(CompileContext context)
    {
        _spelling = context.SetEncoding;
        _pinnedRoutine = context.PinnedRoutine;
        if (_pinnedRoutine is { } pinned
            && !_products.Contains(pinned) && !_narrowings.Contains(pinned) && !_signedNarrowings.Contains(pinned))
            throw new NotSupportedException(
                $"No routine is named '{pinned}'. A product is written as "
                + $"{string.Join(", ", _products.Names)}, a narrowing as {string.Join(", ", _narrowings.Names)} "
                + $"and a signed narrowing as {string.Join(", ", _signedNarrowings.Names)}.");

        Plans = _spelling is null ? null : BranchSupport.Of(_spelling.Set);
    }

    internal void BeginCfgMethod(
        CallConvention own,
        bool isEntryMethod,
        CompileContext context,
        bool disableChecks)
    {
        var seed = context.Seed;
        _layout = context.Registers;
        _memory = context.Memory;
        _boundary = context.Boundary;
        _opaqueEdges = context.OpaqueEdges;
        _constantEncoder = context.ConstantEncoder;
        ReadSet(context);
        _code.Clear();
        _fixups.Clear();
        _methodAddresses.Clear();
        _liveReg.Clear();
        _nodeReserved.Clear();
        _preserveSlots = new Dictionary<ENode, int>();
        _savesAtCall = new Dictionary<ENode, IReadOnlyList<ENode>>();
        _cfgCallPreserves = new Dictionary<ENode, IReadOnlyList<(byte, int)>>();
        _own = own;
        _seed = seed;
        _conventionIdOf = context.ConventionIdOf ?? (static id => id);
        _pathValueOf = context.PathValueOf;
        _pathMutationOf = context.PathMutationOf;
        _argumentSlotsOf = context.ArgumentSlotsOf ?? (static _ => CallConventionSelector.MaxArguments);
        _isEntryMethod = isEntryMethod;
        _framesAreRead = context.Engine.Accepts.CollectorReadsFrames;
        _cfgTwoPass = context.ProgramRunsFilters;
        _cfgInFilter = false;
        _recordJumps.Clear();
        _replayJumps.Clear();
        _disableChecks = disableChecks;
        _haltJumpIndices.Clear();
        _nextScratchPacked = int.MaxValue;
        _cfgEhActive = false;
        _cfgExceptionKeyOffset = 0;
        _cfgExceptionObjectOffset = 0;
        _cfgActiveHandlerOffset = 0;
        _cfgBlockProtectingDesc = -1;
        // A method with no handlers needs the key too because its fault propagates up without trapping.
        _cfgDivZeroMask = ExceptionMask.DivideByZero(seed);
        _cfgRaiseJumps.Clear();
        _propagateJumps.Clear();
        _cfgCodeAddresses.Clear();
        _cfgDispersedCopies.Clear();
        _cfgLocalDistances.Clear();
        _flagReads.Clear();
        _flagSetterIndex = -1;
    }

    internal void SetCfgInFilter(bool inFilter)
    {
        _cfgInFilter = inFilter;
    }

    internal void BeginCfgBlock(
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyDictionary<ENode, int> spillSlots,
        IReadOnlySet<byte> forbiddenRegisters)
    {
        _choices = choices;
        _registers = registers;
        _spillSlots = spillSlots;
        _liveReg.Clear();
        _nodeReserved.Clear();

        _usedRegisters =
            [.. registers.Values, .. _layout.Reserved];
        _usedRegisters.UnionWith(forbiddenRegisters);
        if (_own is { } conv && !_isEntryMethod)
        {
            foreach (var (reg, _) in conv.CalleeSaved)
                _usedRegisters.Add(reg);
            if (conv.ReturnValue.Kind == LocationKind.Register)
                _usedRegisters.Add(conv.ReturnValue.Register);
            // Argument registers are read only when their node is emitted. Using one as scratch before then would
            // destroy the argument.
            foreach (var arg in conv.Arguments)
                if (arg.Kind == LocationKind.Register)
                    _usedRegisters.Add(arg.Register);
        }

        _baseUsed = [.. _usedRegisters];
        _nextScratchCandidate = 1;
    }

    internal void EmitCfgArrivalStores(IReadOnlyList<(byte Arrival, int Slot)> stores)
    {
        if (_own is null || _isEntryMethod) return;

        foreach (var (arrival, slot) in stores)
            CfgStoreSlot(slot, arrival);
    }

    internal void EmitCfgFrameParamLoads(
        IReadOnlyList<(int Offset, byte? HomeRegister, int? HomeSlot)> loads, IReadOnlySet<byte> arrivals)
    {
        if (_own is not { } conv || _isEntryMethod || loads.Count == 0)
            return;

        foreach (var (_, homeRegister, _) in loads)
            if (homeRegister is byte home && arrivals.Contains(home))
                throw new UnsupportedIlException(null,
                    $"A frame-slot parameter is homed in R{home} that an argument of this method arrives in.");

        var avoid = new HashSet<byte>(_layout.Reserved);
        avoid.UnionWith(arrivals);
        var spare = new HashSet<byte>(avoid);
        foreach (var (reg, _) in conv.CalleeSaved)
            avoid.Add(reg);
        if (conv.ReturnValue.Kind == LocationKind.Register)
            avoid.Add(conv.ReturnValue.Register);
        foreach (var (_, homeRegister, _) in loads)
            if (homeRegister is byte r)
                avoid.Add(r);

        // Slot loads must run before register loads while no home has been written. The prologue has already stored the
        // callee-saved registers.
        var scratch = FirstAllocatable(avoid);
        scratch ??= FirstAllocatable(spare);

        foreach (var (offset, homeRegister, homeSlot) in loads)
            if (homeSlot is int slot && homeRegister is null)
            {
                if (scratch is not { } staging)
                    throw new UnsupportedIlException(null,
                        "No free scratch register to stage a frame-slot parameter into its spill slot.");
                LoadSafe(staging, _layout.FramePointer, offset);
                CfgStoreSlot(slot, staging);
            }

        foreach (var (offset, homeRegister, _) in loads)
            if (homeRegister is byte reg)
                LoadSafe(reg, _layout.FramePointer, offset);
    }

    private byte? FirstAllocatable(IReadOnlySet<byte> avoid)
    {
        foreach (var r in _layout.Allocatable)
            if (!avoid.Contains(r))
                return r;

        return null;
    }

    internal GeneratedCode FinishCfg(IReadOnlyList<int> regionStarts)
    {
        var propagateStart = _code.Count;
        EmitPropagateRoutineAndPatch();
        var recordStart = _code.Count;
        EmitRecordRoutineAndPatch();
        var replayStart = _code.Count;
        EmitReplayRoutineAndPatch();

        // The unwinder and the propagate routine are conditional. A mark with no code after it is not a region.
        List<int> starts = [.. regionStarts, propagateStart, recordStart, replayStart];
        starts.RemoveAll(start => start >= _code.Count);
        starts.Sort();
        if (starts.Count == 0 && _code.Count > 0)
            starts.Add(0);

        DropDeadClears(starts);

        // This runs after the clears because dropping one makes a run adjacent. It must run before the flag reads are
        // taken.
        FusePlanned(starts);

        return new GeneratedCode
        {
            Code = [.. _code],
            Fixups = [.. _fixups],
            MethodAddresses = [.. _methodAddresses],
            CodeAddresses = [.. _cfgCodeAddresses],
            DispersedCopies = [.. _cfgDispersedCopies],
            HaltJumpInstructionIndices = [.. _haltJumpIndices],
            BlockStarts = [.. starts.Distinct()],
            AlwaysTakenJumps = [.. _alwaysTakenJumps],
            FlagAdjacencyViolations = StaleFlagReads()
        };
    }

    private void DropDeadClears(List<int> starts)
    {
        var named = NamedIndices(starts);
        var zero = _layout.Zero;
        var dead = new bool[_code.Count];
        var dropped = 0;
        for (var at = 0; at + 1 < _code.Count; at++)
        {
            if (named.Contains(at)) continue;
            if (!Isa.ClearsAgainstZero(_code[at], zero, out var register)) continue;
            if (!Isa.OverwritesWhole(_code[at + 1], register, zero)) continue;

            dead[at] = true;
            dropped++;
        }

        if (dropped == 0) return;

        var moved = new int[_code.Count + 1];
        var next = 0;
        for (var at = 0; at < _code.Count; at++)
        {
            moved[at] = next;
            if (!dead[at]) next++;
        }

        moved[_code.Count] = next;

        List<Instruction> kept = [];
        for (var at = 0; at < _code.Count; at++)
        {
            if (dead[at]) continue;

            var one = _code[at];
            kept.Add(Isa.TargetOf(one) is { } address && address >= 0 && address < moved.Length
                ? Isa.Retargeted(one, moved[address])
                : one);
        }

        Relocate(moved, kept, starts);
    }

    private HashSet<int> NamedIndices(IReadOnlyList<int> starts)
    {
        var named = new HashSet<int>(starts);
        named.UnionWith(_haltJumpIndices);
        named.UnionWith(_alwaysTakenJumps);
        named.UnionWith(_cfgRaiseJumps);
        named.UnionWith(_propagateJumps);
        foreach (var one in _fixups)
        {
            named.Add(one.RaInstructionIndex);
            named.Add(one.JumpInstructionIndex);
            named.Add(one.LocalReturnIndex);
        }

        foreach (var one in _methodAddresses) named.Add(one.InstructionIndex);
        foreach (var one in _cfgCodeAddresses)
        {
            named.Add(one.InstructionIndex);
            named.Add(one.LocalAddress);
        }

        foreach (var copy in _cfgDispersedCopies) named.UnionWith(copy);
        foreach (var (jump, setter) in _flagReads)
        {
            named.Add(jump);
            named.Add(setter);
        }

        foreach (var one in _code)
            if (Isa.TargetOf(one) is { } address)
                named.Add(address);

        return named;
    }

    private void Relocate(int[] moved, List<Instruction> kept, List<int> starts)
    {
        _code.Clear();
        _code.AddRange(kept);

        for (var at = 0; at < starts.Count; at++) starts[at] = moved[starts[at]];
        for (var at = 0; at < _haltJumpIndices.Count; at++)
            _haltJumpIndices[at] = moved[_haltJumpIndices[at]];

        for (var at = 0; at < _alwaysTakenJumps.Count; at++)
            _alwaysTakenJumps[at] = moved[_alwaysTakenJumps[at]];

        for (var at = 0; at < _cfgRaiseJumps.Count; at++)
            _cfgRaiseJumps[at] = moved[_cfgRaiseJumps[at]];

        for (var at = 0; at < _propagateJumps.Count; at++)
            _propagateJumps[at] = moved[_propagateJumps[at]];

        for (var at = 0; at < _methodAddresses.Count; at++)
            _methodAddresses[at] = _methodAddresses[at] with
            {
                InstructionIndex = moved[_methodAddresses[at].InstructionIndex]
            };

        for (var at = 0; at < _cfgCodeAddresses.Count; at++)
            _cfgCodeAddresses[at] = _cfgCodeAddresses[at] with
            {
                InstructionIndex = moved[_cfgCodeAddresses[at].InstructionIndex],
                LocalAddress = moved[_cfgCodeAddresses[at].LocalAddress]
            };

        for (var at = 0; at < _fixups.Count; at++)
            _fixups[at] = _fixups[at] with
            {
                RaInstructionIndex = moved[_fixups[at].RaInstructionIndex],
                JumpInstructionIndex = moved[_fixups[at].JumpInstructionIndex],
                LocalReturnIndex = moved[_fixups[at].LocalReturnIndex]
            };

        for (var at = 0; at < _cfgDispersedCopies.Count; at++)
            _cfgDispersedCopies[at] = [.. _cfgDispersedCopies[at].Select(one => moved[one])];

        // The instruction stores the gap between the two ends. A dropped clear between them changes it.
        for (var at = 0; at < _cfgLocalDistances.Count; at++)
        {
            var (held, from, to) = _cfgLocalDistances[at];
            _cfgLocalDistances[at] = (moved[held], moved[from], moved[to]);
            _code[moved[held]] = Isa.Rewrite(
                _code[moved[held]], Operand.Imm(Value.I64(moved[to] - moved[from])));
        }

        // This is read after the pass. A pair left at its old index would refer to other instructions.
        for (var at = 0; at < _flagReads.Count; at++)
            _flagReads[at] = (moved[_flagReads[at].Jump],
                _flagReads[at].Setter < 0 ? _flagReads[at].Setter : moved[_flagReads[at].Setter]);
    }
}
