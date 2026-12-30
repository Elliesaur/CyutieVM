using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Lifts a stack IR method into the e-graph.</summary>
internal sealed class Lifter
{
    public const int UnknownType = -1;

    private readonly LiftCore _core;

    private readonly IReadOnlyList<StackMethod>? _program;

    public Lifter(
        EGraph.EGraph graph,
        StaticLayout statics,
        BoundaryLayout boundary,
        ITargetEngine engine,
        IReadOnlyList<StackMethod>? program = null,
        ulong seed = 0,
        IReadOnlyDictionary<int, TypeShape>? typeShapes = null,
        ExternalResolver? externals = null,
        ConstantPool? constants = null,
        bool disableChecks = false,
        CallConvention? convention = null)
    {
        _program = program;
        _core = new LiftCore(
            graph, seed, typeShapes ?? new Dictionary<int, TypeShape>(), externals, constants, disableChecks,
            convention, statics, boundary, engine.GeometryOf(statics, convention), engine.Accepts);
    }

    public int AddressTakenSlotCount => _core.AddressTakenSlotCount;

    public EClassId Lift(StackMethod method)
    {
        _core.InitEffect();
        _core.ReserveAddressTakenSlots(method);

        var entry = new State
        {
            Stack = [],
            StackTypes = [],
            Locals = new EClassId[method.LocalCount],
            LocalTypes = Enumerable.Repeat(UnknownType, method.LocalCount).ToArray()
        };

        // An address-taken argument's home is only where it starts. It is copied to its dedicated slot once at the top
        // of the method.
        _core.MirrorAddressTakenArgs();
        return LiftFrom(method, 0, entry);
    }

    private EClassId LiftFrom(StackMethod method, int pc, State state)
    {
        while (true)
        {
            (state, var stop) = Run(method, pc, state, -1);
            var terminator = method.Body[stop];

            if (terminator.Op == StackOp.Ret)
            {
                // Wrapping the value with the final effect keeps the whole effect chain reachable.
                var value = _core.Decode(state.Pop());
                return _core.EmitReturn(value);
            }

            var cond = state.Pop();
            int thenStart, elseStart;
            if (terminator.Op == StackOp.BrFalse)
            {
                thenStart = stop + 1;
                elseStart = terminator.Arg;
            }
            else if (terminator.Op == StackOp.BrTrue)
            {
                thenStart = terminator.Arg;
                elseStart = stop + 1;
            }
            else
            {
                throw new NotSupportedException($"Branch terminator {terminator.Op} is not supported yet.");
            }

            // The first arm must end in the unconditional Br to the merge.
            var (thenState, thenStop) = Run(method, thenStart, state.Clone(), -1);
            if (method.Body[thenStop].Op != StackOp.Br)
                throw new NotSupportedException(
                    $"A diamond's first arm must end in an unconditional Br to the merge (got "
                    + $"{method.Body[thenStop].Op}).");
            var mergePc = method.Body[thenStop].Arg;

            // The second arm stops at the merge to keep the shared code out of both arms.
            var (elseState, _) = Run(method, elseStart, state.Clone(), mergePc);

            state = Merge(cond, thenState, elseState);
            pc = mergePc;
        }
    }

    private State Merge(EClassId cond, State thenState, State elseState)
    {
        if (thenState.Stack.Count != elseState.Stack.Count)
            throw new NotSupportedException("A diamond's two arms left different stack depths at the merge.");

        EClassId Select(EClassId a, EClassId b)
        {
            return _core.EmitSelect(cond, a, b);
        }

        static int MergeType(int a, int b)
        {
            return a == b ? a : UnknownType;
        }

        var stack = new List<EClassId>(thenState.Stack.Count);
        var stackTypes = new List<int>(thenState.Stack.Count);
        for (var i = 0; i < thenState.Stack.Count; i++)
        {
            stack.Add(Select(thenState.Stack[i], elseState.Stack[i]));
            stackTypes.Add(MergeType(thenState.StackTypes[i], elseState.StackTypes[i]));
        }

        var locals = new EClassId[thenState.Locals.Length];
        var localTypes = new int[thenState.Locals.Length];
        for (var i = 0; i < locals.Length; i++)
        {
            locals[i] = Select(thenState.Locals[i], elseState.Locals[i]);
            localTypes[i] = MergeType(thenState.LocalTypes[i], elseState.LocalTypes[i]);
        }

        return new State { Stack = stack, StackTypes = stackTypes, Locals = locals, LocalTypes = localTypes };
    }

    private (State, int) Run(StackMethod method, int start, State state, int stopAt)
    {
        var pc = start;
        while (pc < method.Body.Count)
        {
            if (stopAt >= 0 && pc == stopAt) return (state, pc);
            var ins = method.Body[pc];
            switch (ins.Op)
            {
                case StackOp.Nop:
                    break;

                case StackOp.LdArg:
                    if (_core.AddrTakenArgOffset.TryGetValue(ins.Arg, out var ldArgOffset))
                        state.Push(_core.EmitLoadInd(_core.FrameAddrNode(ldArgOffset), 0));
                    else
                        state.Push(_core.EmitParam(ins.Arg));
                    break;

                case StackOp.LdArgA:
                    state.Push(_core.FrameAddrNode(_core.AddrTakenArgOffset[ins.Arg]));
                    break;

                case StackOp.LdcI4:
                case StackOp.LdcI8:
                    state.Push(_core.EmitConst(ins.Operand));
                    break;

                case StackOp.LdNull:
                    // Null is a Ref to handle 0.
                    state.Push(_core.EmitConst(Value.Ref(_core.Boundary.NullHandle)));
                    break;

                case StackOp.Ldstr:
                    state.Push(_core.EmitLoadString((string)ins.Payload!));
                    break;

                case StackOp.LdLoc:
                    if (_core.AddrTakenLocalOffset.TryGetValue(ins.Arg, out var ldLocOffset))
                        state.Push(_core.EmitLoadInd(_core.FrameAddrNode(ldLocOffset), 0), state.LocalTypes[ins.Arg]);
                    else
                        state.Push(state.Locals[ins.Arg], state.LocalTypes[ins.Arg]);
                    break;

                case StackOp.StLoc:
                    state.LocalTypes[ins.Arg] = state.TypeAt(0);
                    var stLocValue = _core.Decode(state.Pop());
                    if (_core.AddrTakenLocalOffset.TryGetValue(ins.Arg, out var stLocOffset))
                        _core.EmitStoreInd(_core.FrameAddrNode(stLocOffset), stLocValue, 0);
                    else
                        state.Locals[ins.Arg] = stLocValue;
                    break;

                case StackOp.LdLocA:
                    state.Push(_core.FrameAddrNode(_core.AddrTakenLocalOffset[ins.Arg]));
                    break;

                case StackOp.Dup:
                    state.Push(state.Stack[^1], state.TypeAt(0));
                    break;

                case StackOp.Pop:
                    state.Pop();
                    break;

                case StackOp.Add:
                    state.Push(Binary(ENodeOp.Add, state));
                    break;

                case StackOp.Sub:
                    state.Push(Binary(ENodeOp.Sub, state));
                    break;

                case StackOp.Mul:
                    state.Push(Binary(ENodeOp.Mul, state));
                    break;

                case StackOp.Div:
                    state.Push(DivRem(ENodeOp.Div, state));
                    break;

                case StackOp.Rem:
                    state.Push(DivRem(ENodeOp.Rem, state));
                    break;

                case StackOp.And:
                    state.Push(Binary(ENodeOp.And, state));
                    break;

                case StackOp.Or:
                    state.Push(Binary(ENodeOp.Or, state));
                    break;

                case StackOp.Xor:
                    state.Push(Binary(ENodeOp.Xor, state));
                    break;

                case StackOp.Shl:
                    state.Push(Binary(ENodeOp.Shl, state));
                    break;

                case StackOp.Shr:
                    state.Push(Binary(ENodeOp.Shr, state));
                    break;

                case StackOp.Neg:
                    state.Push(_core.EmitUnary(ENodeOp.Sub, _core.Decode(state.Pop())));
                    break;

                case StackOp.Not:
                    state.Push(_core.EmitUnary(ENodeOp.Not, _core.Decode(state.Pop())));
                    break;

                case StackOp.LdInd:
                    state.Push(Load(ins.Arg, state));
                    break;

                case StackOp.StInd:
                    Store(ins.Arg, state);
                    break;

                case StackOp.LdFld:
                    state.Push(LoadField(ins.Arg, state));
                    break;

                case StackOp.StFld:
                    StoreField(ins.Arg, state);
                    break;

                case StackOp.LdFlda:
                    state.Push(FieldAddress(ins.Arg, state));
                    break;

                case StackOp.NewObj:
                    if (ins.Payload is ExternalCallInfo ctorInfo)
                        state.Push(ExternalCall(ctorInfo, state));
                    else if (ins.Payload is TypeShape shape)
                        state.Push(_core.EmitNewObject(shape), shape.TypeId);
                    else
                        state.Push(_core.EmitNewObject(ins.Arg));
                    break;

                case StackOp.NewArr:
                    state.Push(_core.EmitNewArr(state.Pop()));
                    break;

                case StackOp.LdLen:
                    state.Push(_core.EmitLdLen(state.Pop()));
                    break;

                case StackOp.LdElem:
                    LdElemOp(state);
                    break;

                case StackOp.StElem:
                    StElemOp(state);
                    break;

                case StackOp.SpanNew:
                    SpanNewOp(state);
                    break;

                case StackOp.SpanGet:
                    SpanGetOp(state);
                    break;

                case StackOp.SpanSet:
                    SpanSetOp(state);
                    break;

                case StackOp.Box:
                    BoxOp(state, (CastInfo)ins.Payload!);
                    break;

                case StackOp.Unbox:
                    UnboxOp(state, (CastInfo)ins.Payload!);
                    break;

                case StackOp.MkRefAny:
                    MkRefAnyOp(state, (CastInfo)ins.Payload!);
                    break;

                case StackOp.RefAnyVal:
                    RefAnyValOp(state, (CastInfo)ins.Payload!);
                    break;

                case StackOp.RefAnyType:
                    RefAnyTypeOp(state);
                    break;

                case StackOp.Ceq:
                    state.Push(Compare(CmpKind.Equal, false, state));
                    break;

                case StackOp.Clt:
                    state.Push(Compare(CmpKind.Less, false, state));
                    break;

                case StackOp.Cgt:
                    state.Push(Compare(CmpKind.Greater, false, state));
                    break;

                case StackOp.CltUn:
                    state.Push(Compare(CmpKind.Less, true, state));
                    break;

                case StackOp.CgtUn:
                    state.Push(Compare(CmpKind.Greater, true, state));
                    break;

                case StackOp.Call:
                    if (ins.Payload is ExternalCallInfo ext)
                        state.Push(ExternalCall(ext, state));
                    else
                        state.Push(Call(ins.Arg, state));
                    break;

                case StackOp.CallVirt:
                    CallVirtOp(state, (VirtualCallInfo)ins.Payload!);
                    break;

                case StackOp.CastClass:
                    CastClassOp(state, (CastInfo)ins.Payload!);
                    break;

                case StackOp.IsInst:
                    IsInstOp(state, (CastInfo)ins.Payload!);
                    break;

                case StackOp.GetType:
                    GetTypeOp(state);
                    break;

                case StackOp.Typeof:
                    TypeofOp(state, (TypeTokenInfo)ins.Payload!);
                    break;

                case StackOp.Activator:
                    ActivatorOp(state, (ActivatorInfo)ins.Payload!);
                    break;

                case StackOp.Ret:
                case StackOp.Br:
                case StackOp.BrFalse:
                case StackOp.BrTrue:
                case StackOp.Blt:
                case StackOp.Ble:
                    return (state, pc);

                default:
                    throw new NotSupportedException($"Stack op {ins.Op} is not supported yet.");
            }

            pc++;
        }

        return (state, pc - 1);
    }

    private EClassId Binary(ENodeOp op, State state)
    {
        var right = _core.Decode(state.Pop());
        var left = _core.Decode(state.Pop());
        return _core.EmitBinary(op, left, right);
    }

    private EClassId DivRem(ENodeOp op, State state)
    {
        var right = _core.Decode(state.Pop());
        var left = _core.Decode(state.Pop());
        return _core.EmitDivRem(op, left, right, 64);
    }

    private EClassId Compare(int kind, bool unsigned, State state)
    {
        var right = _core.Decode(state.Pop());
        var left = _core.Decode(state.Pop());
        return _core.EmitCompare(kind, unsigned, left, right);
    }

    private EClassId Call(int calleeIndex, State state)
    {
        if (_program is null)
            throw new InvalidOperationException(
                "A Call instruction requires the whole-program method list (pass it to the Lifter) to resolve the "
                + "callee's argument count.");

        var argCount = _program[calleeIndex].ArgumentCount;
        var args = new EClassId[argCount];
        for (var i = argCount - 1; i >= 0; i--)
            args[i] = _core.Decode(state.Pop());

        return _core.EmitCall(calleeIndex, args);
    }

    private EClassId ExternalCall(ExternalCallInfo info, State state)
    {
        if (_core.Externals is null)
            throw new InvalidOperationException(
                "An external call requires an ExternalResolver (pass it to the Lifter) to resolve the methodref's "
                + "syscall index.");

        var argCount = info.ArgCount;
        var args = new EClassId[argCount];
        for (var i = argCount - 1; i >= 0; i--)
            args[i] = _core.Decode(state.Pop());

        return _core.EmitExternalCall(info, args);
    }

    private void CallVirtOp(State state, VirtualCallInfo info)
    {
        var argCount = info.ArgCount;
        var receiverType = state.TypeAt(argCount - 1);

        var args = new EClassId[argCount];
        for (var i = argCount - 1; i >= 0; i--)
            args[i] = state.Pop();

        state.Push(_core.EmitCallVirt(info, receiverType, args));
    }

    private void CastClassOp(State state, CastInfo info)
    {
        var refType = state.TypeAt(0);
        if (refType != UnknownType && refType == info.TargetTypeId)
            return;

        var reference = state.Pop();
        state.Push(_core.EmitCast(info.TargetTypeId, reference), info.TargetTypeId);
    }

    private void IsInstOp(State state, CastInfo info)
    {
        var refType = state.TypeAt(0);
        if (refType != UnknownType)
        {
            var provable = state.Pop();
            if (refType == info.TargetTypeId)
                state.Push(provable, info.TargetTypeId);
            else
                state.Push(_core.EmitConst(Value.Ref(_core.Boundary.NullHandle)));
            return;
        }

        var reference = state.Pop();
        state.Push(_core.EmitIsInst([info.TargetTypeId], reference));
    }

    private void GetTypeOp(State state)
    {
        state.Push(_core.EmitLoadInd(state.Pop(), _core.Geometry.TagOffset));
    }

    private void TypeofOp(State state, TypeTokenInfo info)
    {
        state.Push(_core.EmitTypeof(info.TypeId));
    }

    private void ActivatorOp(State state, ActivatorInfo info)
    {
        state.Push(_core.EmitActivator(info), info.Shape.TypeId);
    }

    private EClassId Load(int offset, State state)
    {
        return _core.EmitLoadInd(state.Pop(), offset);
    }

    private void Store(int offset, State state)
    {
        var value = _core.Decode(state.Pop());
        var pointer = state.Pop();
        _core.EmitStoreInd(pointer, value, offset);
    }

    private EClassId FieldAddress(int offset, State state)
    {
        return _core.EmitLoadFieldAddr(state.Pop(), offset);
    }

    private EClassId LoadField(int offset, State state)
    {
        return _core.EmitLoadField(state.Pop(), offset);
    }

    private void StoreField(int offset, State state)
    {
        var value = _core.Decode(state.Pop());
        var pointer = state.Pop();
        _core.EmitStoreField(pointer, value, offset);
    }

    private void BoxOp(State state, CastInfo info)
    {
        state.Push(_core.EmitBox(info.TargetTypeId, state.Pop()));
    }

    private void UnboxOp(State state, CastInfo info)
    {
        state.Push(_core.EmitUnbox(info.TargetTypeId, state.Pop()));
    }

    private void MkRefAnyOp(State state, CastInfo info)
    {
        state.Push(_core.EmitMkRefAny(info.TargetTypeId, state.Pop()));
    }

    private void RefAnyValOp(State state, CastInfo info)
    {
        state.Push(_core.EmitRefAnyVal(info.TargetTypeId, state.Pop()));
    }

    private void RefAnyTypeOp(State state)
    {
        state.Push(_core.EmitRefAnyType(state.Pop()));
    }

    private void LdElemOp(State state)
    {
        var index = state.Pop();
        var array = state.Pop();
        state.Push(_core.EmitLdElem(array, index));
    }

    private void StElemOp(State state)
    {
        var value = _core.Decode(state.Pop());
        var index = state.Pop();
        var array = state.Pop();
        _core.EmitStElem(array, index, value);
    }

    private void SpanNewOp(State state)
    {
        var length = _core.Decode(state.Pop());
        var (pointer, spanLength) = _core.EmitSpanNew(length);
        state.Push(pointer);
        state.Push(spanLength);
    }

    private void SpanGetOp(State state)
    {
        var index = state.Pop();
        var length = state.Pop();
        var pointer = state.Pop();
        state.Push(_core.EmitSpanGet(pointer, length, index));
    }

    private void SpanSetOp(State state)
    {
        var value = _core.Decode(state.Pop());
        var index = state.Pop();
        var length = state.Pop();
        var pointer = state.Pop();
        _core.EmitSpanSet(pointer, length, index, value);
    }

    private sealed class State
    {
        public required List<EClassId> Stack { get; init; }
        public required List<int> StackTypes { get; init; }
        public required EClassId[] Locals { get; init; }
        public required int[] LocalTypes { get; init; }

        public State Clone()
        {
            return new State
            {
                Stack = [.. Stack],
                StackTypes = [.. StackTypes],
                Locals = [.. Locals],
                LocalTypes = [.. LocalTypes]
            };
        }

        public void Push(EClassId c, int type = UnknownType)
        {
            Stack.Add(c);
            StackTypes.Add(type);
        }

        public EClassId Pop()
        {
            var top = Stack[^1];
            Stack.RemoveAt(Stack.Count - 1);
            StackTypes.RemoveAt(StackTypes.Count - 1);
            return top;
        }

        public int TypeAt(int depthFromTop)
        {
            return StackTypes[^(depthFromTop + 1)];
        }
    }
}
