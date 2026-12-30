using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Fixups;
using CyutieVM.Core.Select.Instructions.Routines;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using EClassId = CyutieVM.Core.EGraph.EClassId;
using ENode = CyutieVM.Core.EGraph.ENode;

namespace CyutieVM.Core.Select.Instructions;

/// <summary>Emits the instruction stream of a scheduled and register assigned graph.</summary>
internal sealed partial class CodeGenerator
{
    private const int StackOverflowTrapAddress = int.MaxValue - 1;

    private readonly List<CodeAddressFixup> _cfgCodeAddresses = [];

    private readonly List<(int At, int From, int To)> _cfgLocalDistances = [];

    private readonly List<int> _cfgRaiseJumps = [];

    private readonly List<Instruction> _code = [];

    private readonly List<CallFixup> _fixups = [];

    private readonly List<(int Jump, int Setter)> _flagReads = [];

    private readonly List<int> _haltJumpIndices = [];

    private readonly List<int> _alwaysTakenJumps = [];

    private readonly Dictionary<ENode, byte> _liveReg = [];

    private readonly List<MethodAddressFixup> _methodAddresses = [];

    private readonly List<byte> _nodeReserved = [];

    private readonly List<int> _propagateJumps = [];

    private Func<int, int> _argumentSlotsOf = static _ => CallConventionSelector.MaxArguments;

    private HashSet<byte> _baseUsed = null!;

    private int _cfgActiveHandlerOffset;

    private int _cfgBlockProtectingDesc = -1;

    private IReadOnlyDictionary<ENode, IReadOnlyList<(byte Register, int Slot)>> _cfgCallPreserves =
        new Dictionary<ENode, IReadOnlyList<(byte, int)>>();

    private long _cfgDivZeroMask;

    private bool _cfgEhActive;

    private int _cfgExceptionKeyOffset;

    private int _cfgExceptionObjectOffset;

    private IReadOnlyDictionary<EClassId, ENode> _choices = null!;

    private ConstantEncoder? _constantEncoder;

    private SetEncoder? _spelling;

    private string? _pinnedRoutine;

    private readonly RoutineSet<Action<byte, byte, byte>> _products;

    private readonly RoutineSet<Action<byte, byte, int>> _narrowings;

    private readonly RoutineSet<Action<byte, byte, int>> _signedNarrowings;

    private int _scratchChosen;

    internal CodeGenerator()
    {
        _products = new RoutineSet<Action<byte, byte, byte>>(
        [
            new EmissionRoutine<Action<byte, byte, byte>>
            {
                Name = "ascending", Scratch = 5, Write = MulAscending
            },
            new EmissionRoutine<Action<byte, byte, byte>>
            {
                Name = "descending", Scratch = 4, Write = MulDescending
            },
            new EmissionRoutine<Action<byte, byte, byte>>
            {
                Name = "running", Scratch = 5, Write = MulRunning
            },
            new EmissionRoutine<Action<byte, byte, byte>>
            {
                Name = "running-branched", Scratch = 5,
                Write = MulRunningBranched
            }
        ]);
        _narrowings = new RoutineSet<Action<byte, byte, int>>(
        [
            Narrowing("masked", 0, NarrowMasked),
            Narrowing("shifted", 0, NarrowShifted)
        ]);
        _signedNarrowings = new RoutineSet<Action<byte, byte, int>>(
        [
            Narrowing("masked-subtract", 1, NarrowMaskedSubtract),
            Narrowing("masked-exclusive", 3, NarrowMaskedExclusive),
            Narrowing("shifted-subtract", 1, NarrowShiftedSubtract),
            Narrowing("shifted-exclusive", 3, NarrowShiftedExclusive)
        ]);
    }

    /// <summary>
    ///     Gets how this build's jumps decide each sense. A <c>null</c> value means this machine's own jumps.
    /// </summary>
    internal IReadOnlyDictionary<BranchSense, BranchPlan>? Plans { get; private set; }

    private Func<int, int> _conventionIdOf = static id => id;
    private bool _disableChecks;

    private int _flagSetterIndex = -1;

    private bool _isEntryMethod;

    private bool _framesAreRead;

    private bool _cfgTwoPass;

    private bool _cfgInFilter;

    private readonly List<int> _recordJumps = [];

    private readonly List<int> _replayJumps = [];

    private RegisterLayout _layout = RegisterLayout.Canonical;
    private MemoryMap _memory = MemoryMap.Canonical;

    private BoundaryLayout _boundary = BoundaryLayout.Canonical;

    private byte _nextScratchCandidate;
    private int _nextScratchPacked;
    private CallConvention? _own;

    private Func<SiteId, PathMutation>? _pathMutationOf;

    private Func<int, long>? _pathValueOf;

    private IReadOnlyDictionary<ENode, int> _preserveSlots = null!;
    private IReadOnlyDictionary<ENode, byte> _registers = null!;
    private IReadOnlyDictionary<ENode, IReadOnlyList<ENode>> _savesAtCall = null!;
    private ulong _seed;

    private int _opaqueEdges;
    private IReadOnlyDictionary<ENode, int> _spillSlots = null!;
    private HashSet<byte> _usedRegisters = null!;

    internal RegisterLayout Registers => _layout;

    internal MemoryMap Memory => _memory;

    /// <summary>Gets whether a collection reads this build's frames.</summary>
    internal bool FramesAreRead => _framesAreRead;

    private byte PropagateKeyRegister => _layout.PropagateKey;

    private byte PropagateObjectRegister => _layout.PropagateObject;

    private byte PropagateScratchA => _layout.PropagateScratchA;

    private byte PropagateScratchB => _layout.PropagateScratchB;

    /// <summary>Gets the address of the next instruction in this method.</summary>
    internal int CodeCount => _code.Count;

    /// <summary>Gets the divide by zero jumps that are patched once the unwinder is placed.</summary>
    internal IReadOnlyList<int> CfgRaiseJumps => _cfgRaiseJumps;

    private void Emit(ENode node)
    {
        switch (node.Op)
        {
            // A return emits nothing here because the final move in Generate puts its value in RA.
            case ENodeOp.Effect:
            case ENodeOp.Region:
            case ENodeOp.Return:
                break;

            case ENodeOp.Param:
                EmitParam(node);
                break;

            case ENodeOp.BlockInput:
                break;

            case ENodeOp.Const:
                EmitConst(node);
                break;

            case ENodeOp.Add:
                MovSafe(Reg(node), Operand.Reg(RegOf(node.Children[0])));
                Add(Reg(node), Operand.Reg(RegOf(node.Children[1])));
                break;

            case ENodeOp.Sub:
                EmitSub(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]));
                break;

            case ENodeOp.And:
                MovSafe(Reg(node), Operand.Reg(RegOf(node.Children[0])));
                AndInto(Reg(node), RegOf(node.Children[1]));
                break;

            case ENodeOp.Or:
                EmitOr(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]));
                break;

            case ENodeOp.Xor:
                EmitXor(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]));
                break;

            case ENodeOp.Mul:
                EmitMul(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]));
                break;

            case ENodeOp.Div:
                EmitDivRem(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]), false, node.Aux);
                break;

            case ENodeOp.Rem:
                EmitDivRem(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]), true, node.Aux);
                break;

            case ENodeOp.DivUn:
                EmitDivRemUnsigned(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]), false);
                break;

            case ENodeOp.RemUn:
                EmitDivRemUnsigned(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]), true);
                break;

            case ENodeOp.AddOvf:
                EmitCheckedBinary(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]),
                    ENodeOp.Add, node.Aux);
                break;

            case ENodeOp.SubOvf:
                EmitCheckedBinary(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]),
                    ENodeOp.Sub, node.Aux);
                break;

            case ENodeOp.MulOvf:
                EmitCheckedBinary(Reg(node), RegOf(node.Children[0]), RegOf(node.Children[1]),
                    ENodeOp.Mul, node.Aux);
                break;

            case ENodeOp.RaiseIf:
                if (!_disableChecks)
                    EmitRaiseIfNonZero(RegOf(node.Children[0]), node.Aux);
                break;

            case ENodeOp.Not:
                EmitComplement(Reg(node), RegOf(node.Children[0]));
                break;

            case ENodeOp.Shl:
                MovSafe(Reg(node), Operand.Reg(RegOf(node.Children[0])));
                _code.Add(Isa.ShiftLeft(Operand.Reg(Reg(node)),
                    Operand.Reg(RegOf(node.Children[1]))));
                break;

            case ENodeOp.Shr:
                MovSafe(Reg(node), Operand.Reg(RegOf(node.Children[0])));
                _code.Add(Isa.ShiftRight(Operand.Reg(Reg(node)),
                    Operand.Reg(RegOf(node.Children[1]))));
                break;

            case ENodeOp.Truncate:
                var (w, s) = TruncateAux.Unpack(node.Aux);
                EmitTruncate(Reg(node), RegOf(node.Children[0]), w, s);
                break;

            case ENodeOp.Cmp:
                EmitOrdering(RegOf(node.Children[0]), RegOf(node.Children[1]), node.Aux);
                break;

            case ENodeOp.Load:
                MovSafe(Reg(node), Operand.Mem(RegOf(node.Children[0]), node.Aux));
                break;

            case ENodeOp.Store:
                EmitStore(RegOf(node.Children[0]), node.Aux, RegOf(node.Children[1]));
                break;

            case ENodeOp.SelectOnCompare:
                EmitSelectOnCompare(node);
                break;

            case ENodeOp.Select:
                EmitMaskSelect(Reg(node), RegOf(node.Children[0]),
                    RegOf(node.Children[1]), RegOf(node.Children[2]));
                break;

            case ENodeOp.Call:
                EmitCall(node);
                break;

            case ENodeOp.CallVirt:
                EmitCallVirt(node);
                break;

            case ENodeOp.Syscall:
                EmitSyscall(node);
                break;

            case ENodeOp.MethodAddr:
                EmitMethodAddr(node);
                break;

            case ENodeOp.CastCheck:
                EmitCastCheck(node);
                break;

            case ENodeOp.BoundsCheck:
                EmitBoundsCheck(node);
                break;

            case ENodeOp.NullCheck:
                EmitNullCheck(node);
                break;

            case ENodeOp.ExceptionKey:
                LoadSafe(Reg(node), _layout.FramePointer, _cfgExceptionKeyOffset);
                break;

            case ENodeOp.ExceptionObject:
                LoadSafe(Reg(node), _layout.FramePointer, _cfgExceptionObjectOffset);
                break;

            case ENodeOp.FaultingValue:
                MovSafe(Reg(node), Operand.Reg(RegOf(node.Children[0])));
                break;

            case ENodeOp.FrameAddr:
                EmitFrameAddr(node);
                break;

            default:
                throw new NotSupportedException($"Code generation for {node.Op} is not implemented yet.");
        }
    }

    private void EmitConst(ENode node)
    {
        var dst = Reg(node);
        if (_constantEncoder is { } encoder
            && encoder.TryEncode(dst, TryScratch(), node.Constant) is { } decode)
        {
            _code.AddRange(decode);
            return;
        }

        MovSafe(dst, Operand.Imm(node.Constant));
    }

    private void EmitParam(ENode node)
    {
        if (_own is null) return;
        if (_isEntryMethod)
        {
            var hostSeeded = _layout.EntryArgument(node.Aux);
            SafeMoveReg(Reg(node), hostSeeded);
            return;
        }

        // A standalone instance method's `this` has Index == -1 when no caller binds its receiver. Indexing the
        // arguments with it would throw.
        if (node.Aux < 0)
            throw new UnsupportedIlException(null,
                "standalone instance method reads 'this' with no bound receiver");
        var loc = _own.Arguments[node.Aux];
        if (loc.Kind == LocationKind.FrameSlot)
        {
            LoadSafe(Reg(node), _layout.FramePointer, loc.Offset);
            return;
        }

        SafeMoveReg(Reg(node), loc.Register);
    }

    private void EmitMethodAddr(ENode node)
    {
        var dst = Reg(node);
        Clear(dst);
        var index = _code.Count;
        _code.Add(Isa.Add(Operand.Reg(dst), Operand.Imm(Value.I64(0))));
        _methodAddresses.Add(new MethodAddressFixup(index, node.Aux));
    }

    private void EmitFrameAddr(ENode node)
    {
        EmitFramePointerPlus(Reg(node), node.Aux);
    }

    internal void EmitFramePointerPlus(byte dst, int offset)
    {
        MovSafe(dst, Operand.Reg(_layout.FramePointer));
        Add(dst, Operand.Imm(Value.I64(offset)));
    }

    private void EmitSelectEqual(byte dst, byte thenReg, byte elseReg)
    {
        var jltIndex = EmitCondJump(BranchSense.Less);
        var jleIndex = EmitCondJump(BranchSense.LessOrEqual);

        // Falling through means the two are not equal.
        var elseAddr = _code.Count;
        MovSafe(dst, Operand.Reg(elseReg));
        var uncondIndex = EmitUnconditionalJump(Operand.TargetAddr(-1));

        var thenAddr = _code.Count;
        MovSafe(dst, Operand.Reg(thenReg));
        var endAddr = _code.Count;

        PatchTarget(jltIndex, elseAddr);
        PatchTarget(jleIndex, thenAddr);
        PatchTarget(uncondIndex, endAddr);
    }

    private void EmitSelectOn(BranchSense guard, byte dst, byte thenEdge, byte elseEdge)
    {
        var guardIndex = EmitCondJump(guard);
        MovSafe(dst, Operand.Reg(elseEdge));
        var uncondIndex = EmitUnconditionalJump(Operand.TargetAddr(-1));
        var takenAddr = _code.Count;
        MovSafe(dst, Operand.Reg(thenEdge));
        var endAddr = _code.Count;

        PatchTarget(guardIndex, takenAddr);
        PatchTarget(uncondIndex, endAddr);
    }

    private void EmitSub(byte dst, byte left, byte right)
    {
        var tmp = Scratch();
        EmitNegate(tmp, right);
        MovSafe(dst, Operand.Reg(left));
        Add(dst, Operand.Reg(tmp));
        MarkFlagSetter();
    }

    private void EmitOrdering(byte left, byte right, int kind)
    {
        if (kind == CmpKind.Equal)
        {
            EmitSub(Scratch(), left, right);

            return;
        }

        byte halved = Scratch(), other = Scratch(), spare = Scratch();
        EmitHalf(halved, left, spare);
        EmitHalf(other, right, spare);
        EmitNegate(spare, other);
        Add(halved, Operand.Reg(spare));

        Overwrite(other, Operand.Reg(halved));
        _code.Add(Isa.ShiftRight(Operand.Reg(other), Operand.Imm(Value.I64(63))));
        EmitNegate(spare, halved);
        _code.Add(Isa.ShiftRight(Operand.Reg(spare), Operand.Imm(Value.I64(63))));
        EmitNegate(halved, other);
        Add(halved, Operand.Reg(spare));
        Add(halved, Operand.Reg(halved));

        Overwrite(other, Operand.Reg(left));
        _code.Add(Isa.And(Operand.Reg(other), Operand.Imm(Value.I64(1))));
        Add(halved, Operand.Reg(other));
        Overwrite(other, Operand.Reg(right));
        _code.Add(Isa.And(Operand.Reg(other), Operand.Imm(Value.I64(1))));
        EmitNegate(spare, other);
        Add(halved, Operand.Reg(spare));
        MarkFlagSetter();
    }

    private void EmitHalf(byte dst, byte src, byte spare)
    {
        Overwrite(dst, Operand.Reg(src));
        _code.Add(Isa.ShiftRight(Operand.Reg(dst), Operand.Imm(Value.I64(1))));
        Overwrite(spare, Operand.Reg(src));
        _code.Add(Isa.And(Operand.Reg(spare), Operand.Imm(Value.I64(long.MinValue))));
        Add(dst, Operand.Reg(spare));
    }

    private void EmitComplement(byte dst, byte src)
    {
        if (Isa.Complement(_spelling, Operand.Reg(dst), Operand.Reg(src)) is { } fused)
        {
            _code.Add(fused);

            return;
        }

        MovSafe(dst, Operand.Reg(src));
        _code.Add(Isa.Not(Operand.Reg(dst)));
    }

    private void EmitNegate(byte dst, byte src)
    {
        if (Isa.Negate(_spelling, Operand.Reg(dst), Operand.Reg(src)) is { } fused)
        {
            _code.Add(fused);

            return;
        }

        EmitComplement(dst, src);
        Add(dst, Operand.Imm(Value.I64(1)));
    }

    /// <summary>
    ///     Overwrites a register from any operand. Unlike <see cref="MovSafe" /> it does not assume the destination is
    ///     zero.
    /// </summary>
    internal void Overwrite(byte dst, Operand src)
    {
        // The clear and add below would zero it.
        if (src.Kind == OperandKind.Register && src.Register == dst)
            return;

        if (Isa.Move(_spelling, Operand.Reg(dst), src) is { } overwrite)
        {
            _code.Add(overwrite);

            return;
        }

        Clear(dst);
        _code.Add(Isa.Add(Operand.Reg(dst), src));
    }

    private void Clear(byte dst)
    {
        const int half = 32;

        // Arms this set cannot write are not counted. A fall through would give the AND with the zero register an extra
        // share.
        var naming = Isa.Clearing(_spelling, Operand.Reg(dst));
        var loading = Isa.Move(_spelling, Operand.Reg(dst), Operand.Imm(Value.I64(0)));
        var arms = 3UL + (naming is null ? 0UL : 1UL) + (loading is null ? 0UL : 1UL);

        switch (SeededRandom.Hash(_seed, (ulong)_code.Count) % arms)
        {
            case 1:
                _code.Add(Isa.And(Operand.Reg(dst), Operand.Imm(Value.I64(0))));
                break;
            case 2:
                _code.Add(Isa.ShiftLeft(Operand.Reg(dst), Operand.Imm(Value.I64(half))));
                _code.Add(Isa.ShiftLeft(Operand.Reg(dst), Operand.Imm(Value.I64(half))));
                break;

            case 3 when (naming ?? loading) is { } spelled:
                _code.Add(spelled);
                break;
            case 4 when loading is { } loaded:
                _code.Add(loaded);
                break;
            default:
                AndInto(dst, _layout.Zero);
                break;
        }
    }

    private void NegInPlace(byte r)
    {
        EmitNegate(r, r);
    }

    private void Neg(byte dst, byte src)
    {
        Overwrite(dst, Operand.Reg(src));
        NegInPlace(dst);
    }

    internal void SubFlags(byte dst, byte left, byte right, byte tmp)
    {
        EmitNegate(tmp, right);
        Overwrite(dst, Operand.Reg(left));
        _code.Add(Isa.Add(Operand.Reg(dst), Operand.Reg(tmp)));
        MarkFlagSetter();
    }

    private void SubInPlace(byte dst, byte subtrahend, byte tmp)
    {
        EmitNegate(tmp, subtrahend);
        _code.Add(Isa.Add(Operand.Reg(dst), Operand.Reg(tmp)));
    }

    internal int EmitCondJump(BranchSense sense)
    {
        return EmitFlagReadingJump(sense, Operand.TargetAddr(-1));
    }

    private void MarkFlagSetter()
    {
        _flagSetterIndex = _code.Count - 1;
    }

    private int EmitFlagReadingJump(BranchSense sense, Operand target)
    {
        var index = _code.Count;
        _code.Add(Isa.Jump(_spelling, sense, target) ?? Isa.Jump(sense, target));
        _flagReads.Add((index, _flagSetterIndex));
        return index;
    }

    internal void PatchTarget(int index, int address)
    {
        _code[index] = Isa.Retarget(_code[index], Operand.TargetAddr(address));
    }

    internal void EmitStore(byte ptrReg, int offset, byte valueReg)
    {
        var dst = Operand.Mem(ptrReg, offset);

        if (Isa.Move(_spelling, dst, Operand.Reg(valueReg)) is { } overwrite)
        {
            _code.Add(overwrite);

            return;
        }

        // Only the AND form of a clear accepts a cell.
        if (dst.Kind == OperandKind.Register) Clear(dst.Register);
        else _code.Add(Isa.Clear(dst, Operand.Reg(_layout.Zero)));

        _code.Add(Isa.Add(dst, Operand.Reg(valueReg)));
    }

    /// <summary>
    ///     Moves <paramref name="src" /> into <paramref name="dst" /> whatever <paramref name="dst" /> already
    ///     contains.
    /// </summary>
    internal void SafeMoveReg(byte dst, byte src)
    {
        if (dst == src) return;

        Overwrite(dst, Operand.Reg(src));
    }

    /// <summary>
    ///     Sets <paramref name="dst" /> to zero and returns the instruction whose immediate a later pass replaces.
    /// </summary>
    internal int EmitPlaceholderImmediate(byte dst)
    {
        // A linker rewrites the source of any instruction and an overwrite can therefore contain the placeholder.
        if (Isa.Move(_spelling, Operand.Reg(dst), Operand.Imm(Value.I64(0))) is { } overwrite)
        {
            var at = _code.Count;
            _code.Add(overwrite);

            return at;
        }

        Clear(dst);
        var index = _code.Count;
        _code.Add(Isa.Add(Operand.Reg(dst), Operand.Imm(Value.I64(0))));
        return index;
    }

    internal int EmitUnconditionalJump(Operand target)
    {
        var (setter, jump) = UnconditionalJump.Draw(Isa.JumpSenses, _layout.Zero, _seed, _code.Count);
        if (setter is { } forced)
        {
            _code.Add(forced);
            MarkFlagSetter();
        }

        var at = EmitFlagReadingJump(jump, target);
        _alwaysTakenJumps.Add(at);

        return at;
    }

    /// <summary>
    ///     Emits one block's edge to another as an opaque edge where this site allows it. The free registers contain no
    ///     live value at the edge. The correlated ones are live and come with the bits proved zero.
    /// </summary>
    internal int EmitUnconditionalEdge(
        Operand target, IReadOnlyList<byte> free, IReadOnlyList<(byte Register, ulong Zero)> correlated)
    {
        if (Opaquely(target, free, correlated) is not { } opaque) return EmitUnconditionalJump(target);

        foreach (var instruction in opaque.Setter) _code.Add(instruction);
        MarkFlagSetter();

        var at = EmitFlagReadingJump(opaque.Jump, target);
        _alwaysTakenJumps.Add(at);

        return at;
    }

    private (List<Instruction> Setter, BranchSense Jump)? Opaquely(
        Operand target, IReadOnlyList<byte> free, IReadOnlyList<(byte Register, ulong Zero)> correlated)
    {
        if (target.Kind == OperandKind.Target && !target.IsIndirect
                                             && target.Offset >= 0 && target.Offset <= _code.Count)
            return null;

        if (OpaquePredicate.Force(_spelling, _layout, free, _opaqueEdges, _seed, _code.Count, correlated)
            is not { } opaque)
            return null;

        return UnconditionalJump.TakenOn(Isa.JumpSenses, opaque.Outcome, _seed, _code.Count) is { } jump
            ? (opaque.Setter, jump)
            : null;
    }

    private void Add(byte dst, Operand src)
    {
        _code.Add(Isa.Add(Operand.Reg(dst), src));
    }

    internal void AndInto(byte dst, byte src)
    {
        _code.Add(Isa.And(Operand.Reg(dst), Operand.Reg(src)));
    }

    internal void ResetScratch()
    {
        if (_own is null) return;
        _usedRegisters = [.. _baseUsed];
        _nextScratchCandidate = 1;
    }

    private byte RegOf(EClassId child)
    {
        return Reg(_choices[child]);
    }

    private byte Reg(ENode node)
    {
        return _liveReg.TryGetValue(node, out var r) ? r : _registers[node];
    }

    private int SlotOffset(int slotIndex)
    {
        return _own!.SpillBaseOffset + slotIndex;
    }

    private byte ReloadFromSpill(int slotIndex)
    {
        var r = Scratch();
        LoadSafe(r, _layout.FramePointer, SlotOffset(slotIndex));
        return r;
    }

    /// <summary>
    ///     Reserves a cleared scratch register until <see cref="EndNode" />. It survives <see cref="ResetScratch" />
    ///     and needs a convention.
    /// </summary>
    internal byte ReserveScratch()
    {
        var r = Scratch();
        _baseUsed.Add(r);
        _nodeReserved.Add(r);
        return r;
    }

    private byte? TryScratch()
    {
        if (_own is null) return Scratch();

        var probe = _nextScratchCandidate;
        while (probe <= _layout.MaxRegister && _usedRegisters.Contains(probe)) probe++;
        return probe > _layout.MaxRegister ? null : Scratch();
    }

    internal void SetCfgCallPreserves(IReadOnlyDictionary<ENode, IReadOnlyList<(byte Register, int Slot)>> preserves)
    {
        _cfgCallPreserves = preserves;
    }

    internal void EmitCfgNode(ENode node)
    {
        ResetScratch();
        BeginNode(node);
        Emit(node);
        EndNode(node);
    }

    internal void EmitCfgCompareConst(byte valueReg, long constant)
    {
        // The value is marked used because taking a scratch could otherwise clear its home.
        if (_own is not null) _usedRegisters.Add(valueReg);

        var constReg = Scratch();
        MovSafe(constReg, Operand.Imm(Value.I64(constant)));
        EmitSub(Scratch(), valueReg, constReg);
    }

    internal void CfgLoadSlot(byte dst, int slotIndex)
    {
        LoadSafe(dst, _layout.FramePointer, SlotOffset(slotIndex));
    }

    internal void CfgStoreSlot(int slotIndex, byte src)
    {
        EmitStore(_layout.FramePointer, SlotOffset(slotIndex), src);
    }
}
