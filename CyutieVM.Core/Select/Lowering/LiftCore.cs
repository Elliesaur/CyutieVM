using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Heap;
using CyutieVM.Core.Vm.Reflection;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Contains the shared emit part of lifting.</summary>
internal sealed partial class LiftCore
{
    private readonly Dictionary<int, int> _addrTakenArgOffset = [];

    private readonly Dictionary<int, int> _addrTakenLocalOffset = [];

    private readonly HashSet<EClassId> _pendingCompares = [];

    private readonly Dictionary<EClassId, CilInstruction> _provenance = [];

    internal LiftCore(
        EGraph.EGraph graph,
        ulong seed,
        IReadOnlyDictionary<int, TypeShape> typeShapes,
        ExternalResolver? externals,
        ConstantPool? constants,
        bool disableChecks,
        CallConvention? convention,
        StaticLayout statics,
        BoundaryLayout boundary,
        IFormGeometry geometry,
        EngineAcceptance accepts,
        IReadOnlyDictionary<TypeDefinition, TypeShape>? objectShapes = null)
    {
        Geometry = geometry;
        Accepts = accepts;
        Graph = graph;
        Seed = seed;
        TypeShapes = typeShapes;
        Externals = externals;
        Constants = constants;
        DisableChecks = disableChecks;
        Convention = convention;
        Statics = statics;
        Boundary = boundary;
        ObjectShapes = objectShapes;
    }

    /// <summary>Gets or sets whether an equality's residue covers more than one input.</summary>
    internal bool WidensResidue { get; set; }

    /// <summary>Gets or sets the method's argument count including the receiver.</summary>
    internal int ArgumentCount { get; set; }

    internal EGraph.EGraph Graph { get; }

    /// <summary>Gets the instructions kept whole. A stored node refers to one by index.</summary>
    internal InstructionTable InstructionTable { get; } = new();

    internal ulong Seed { get; }

    internal IReadOnlyDictionary<int, TypeShape> TypeShapes { get; }

    internal IReadOnlyDictionary<TypeDefinition, TypeShape>? ObjectShapes { get; }

    /// <summary>Gets the host boundary's resolver. It is <c>null</c> when this lift makes no host calls.</summary>
    internal ExternalResolver? Externals { get; }

    /// <summary>Gets the pool a literal interns into. It is <c>null</c> when this lift adds none.</summary>
    internal ConstantPool? Constants { get; }

    internal bool DisableChecks { get; }

    /// <summary>Gets the method's calling convention. It is <c>null</c> for a lone compile.</summary>
    internal CallConvention? Convention { get; }

    internal StaticLayout Statics { get; }

    internal BoundaryLayout Boundary { get; }

    internal IFormGeometry Geometry { get; }

    internal EngineAcceptance Accepts { get; }

    internal CompileReads? Reads { get; set; }

    private int? AllocationHostCall =>
        Reads is null
            ? Accepts.AllocCall
            : Reads.Read(static sources => sources.Engine.Accepts.AllocCall);

    private bool StaticHeapIsBounded =>
        Reads is null
            ? Accepts.StaticHeapBounded
            : Reads.Read(static sources => sources.Engine.Accepts.StaticHeapBounded);

    /// <summary>Gets by handle class where each string literal's cells begin.</summary>
    internal Dictionary<EClassId, long> LiteralRuns { get; } = [];

    internal ReferenceKindMap<EClassId> ReferenceKinds { get; } = new();

    /// <summary>Gets or sets the effect token that each effect-threaded <c>Emit</c> advances.</summary>
    internal EClassId Effect { get; set; }

    internal int AddressTakenSlotCount { get; private set; }

    /// <summary>Gets by local index the frame offset of each local whose address the method takes.</summary>
    internal IReadOnlyDictionary<int, int> AddrTakenLocalOffset => _addrTakenLocalOffset;

    /// <summary>Gets by physical index the frame offset of each argument whose address the method takes.</summary>
    internal IReadOnlyDictionary<int, int> AddrTakenArgOffset => _addrTakenArgOffset;

    internal IReadOnlyDictionary<EClassId, CilInstruction> Provenance => _provenance;

    internal void RecordProvenance(EClassId id, CilInstruction? origin)
    {
        if (origin is not null) _provenance.TryAdd(id, origin);
    }

    internal EClassId InitEffect()
    {
        Effect = Graph.Add(new ENode(ENodeOp.Effect, []));
        return Effect;
    }

    internal void ReserveAddressTakenSlots(StackMethod method)
    {
        var addrLocals = new SortedSet<int>();
        var addrArgs = new SortedSet<int>();
        foreach (var ins in method.Body)
            if (ins.Op == StackOp.LdLocA) addrLocals.Add(ins.Arg);
            else if (ins.Op == StackOp.LdArgA) addrArgs.Add(ins.Arg);
        if (addrLocals.Count == 0 && addrArgs.Count == 0) return;

        if (Convention is null)
            throw new NotSupportedException(
                "ldloca/ldarga requires a method compiled as part of a program (Compiler.CompileProgram) to get a "
                + "CallConvention with frame layout.");

        var next = 0;

        int TakeAddrSlot()
        {
            if (next >= Geometry.SpillSlots)
                throw new NotSupportedException(
                    $"Method needs more than {Geometry.SpillSlots} address-taken frame slots.");
            return Geometry.SpillBasePlace + Geometry.SpillSlots - 1 - next++;
        }

        foreach (var i in addrArgs) _addrTakenArgOffset[i] = TakeAddrSlot();
        foreach (var i in addrLocals) _addrTakenLocalOffset[i] = TakeAddrSlot();

        AddressTakenSlotCount = next;
    }

    internal static int ReserveSizedRegion(CallConvention convention, int alreadyReservedFromTop, int cells)
    {
        // C# can ask for zero cells with an address-taken struct that has no fields. The unsupported exception demotes
        // only this method where an argument exception would fail the whole compile.
        if (cells <= 0)
            throw new UnsupportedIlException(null,
                $"A frame region of {cells} cell(s) was requested; a memory-backed receiver with no storage of its "
                + $"own (e.g. a field-less struct) is not supported.");
        if (alreadyReservedFromTop + cells > convention.ReservedCellCount)
            throw new UnsupportedIlException(null,
                $"A {cells}-cell frame region needs more room than the {convention.ReservedCellCount}-cell reserved "
                + $"band this method's frame was sized for ({alreadyReservedFromTop} cell(s) already claimed there).");
        // Regions are taken from the top of the reserved band. They stay clear of the overflow arguments and the spill
        // band.
        return convention.FrameSize - alreadyReservedFromTop - cells;
    }

    internal void MirrorAddressTakenArgs()
    {
        foreach (var (argIndex, offset) in _addrTakenArgOffset)
        {
            var param = EmitParam(argIndex);
            EmitStoreInd(FrameAddrNode(offset), param, 0);
        }
    }

    internal EClassId FrameAddrNode(int offset)
    {
        return Graph.Add(new ENode(ENodeOp.FrameAddr, [], aux: offset));
    }

    internal EClassId EmitConst(Value value)
    {
        var constant = Graph.AddConst(value);

        // Every reference constant here is null or a pooled string and the object table resolves both.
        if (value.Tag == ValueTag.Ref) ReferenceKinds.Record(constant, ReferenceKind.Handle);

        return constant;
    }

    internal EClassId EmitParam(int argIndex)
    {
        return Graph.Add(new ENode(ENodeOp.Param, [], aux: argIndex));
    }

    internal EClassId EmitBlockInput(int index)
    {
        return Graph.Add(new ENode(ENodeOp.BlockInput, [], aux: index));
    }

    /// <summary>Keeps one instruction whole with the classes of its lowered operands.</summary>
    internal EClassId EmitStored(
        CilInstruction instruction, ReadOnlySpan<EClassId> operands, TypeSignature? resultType = null)
    {
        var children = new EClassId[operands.Length + 1];
        operands.CopyTo(children);
        children[^1] = Effect;

        var carried = Graph.Add(
            new ENode(ENodeOp.Stored, children, aux: InstructionTable.Add(instruction, resultType)));
        Effect = carried;

        return carried;
    }

    internal EClassId EmitReturn(EClassId value)
    {
        return Graph.Add(new ENode(ENodeOp.Return, [value, Effect]));
    }

    internal EClassId EmitCall(int calleeIndex, EClassId[] args)
    {
        var call = Graph.Add(new ENode(ENodeOp.Call, [.. args, Effect], aux: calleeIndex));
        Effect = call;
        return call;
    }

    internal EClassId EmitExternalCall(ExternalCallInfo info, EClassId[] args)
    {
        if (Externals is null)
            throw new InvalidOperationException(
                "An external call requires an ExternalResolver (pass it to the Lifter) to resolve the methodref's "
                + "syscall index.");

        args = ExpandAsyncBuilderOperands(info, args);
        args = CopyArraysToHost(info, args, out var copied);

        var told = GetSiteDistinguished(info, args);
        RequireMarshallableReferences(info, args, told);
        RefuseTrackedBuilders(args);
        if (told is not null && Accepts.AddressCheckRaises) RaiseWhereDistinguished(told, args);

        // A site that distinguishes values is its own host call and sites that pass only host values need no
        // conversion.
        if (told is not null)
            info = info with { Reference = info.Reference with { DistinguishedSignature = DistinguishedSignatureOf(told) } };

        // This cannot fail. ExternalBinder has already made every refusal against the signature.
        var index = Externals.Resolve(info);

        var call = Graph.Add(new ENode(ENodeOp.Syscall, [.. args, Effect], aux: index));

        // A pure call is not added to the effect chain. A program that never reads its result never makes it.
        if (!PureFrameworkCalls.Contains(info.Descriptor)) Effect = call;

        // The marshaller returns a handle. A level returns a cell of this machine's memory and a distinguished result
        // may be either.
        ReferenceKinds.Record(
            call,
            info.HostCall == HostCallKind.Level
                ? GetResultKind(info)
                : ResultIsDistinguished(info)
                    ? ReferenceKind.Unknown
                    : ReferenceKind.Handle);

        CopyArraysBack(copied);

        return CopyReturnedArray(info, call);
    }

    private EClassId[] ExpandAsyncBuilderOperands(ExternalCallInfo info, EClassId[] args)
    {
        if (info.Descriptor is not { } descriptor) return args;
        if (!AsyncBuilderMarshal.IsBuilder(descriptor.DeclaringType)) return args;
        if (descriptor.Signature is not { } signature) return args;

        var generics = new AsmResolver.DotNet.Signatures.GenericContext(
            (descriptor.DeclaringType as AsmResolver.DotNet.TypeSpecification)?.Signature as GenericInstanceTypeSignature,
            (descriptor as AsmResolver.DotNet.MethodSpecification)?.Signature);

        var first = info.IsInstanceMethod ? 1 : 0;
        if (args.Length != first + signature.ParameterTypes.Count) return args;

        List<EClassId> expanded = [];
        for (var i = 0; i < first; i++) expanded.Add(args[i]);

        var widened = false;
        for (var i = 0; i < signature.ParameterTypes.Count; i++)
        {
            var operand = args[first + i];
            var parameter = signature.ParameterTypes[i].InstantiateGenericTypes(generics);

            switch (AsyncBuilderMarshal.OperandOf(parameter))
            {
                case AsyncBuilderOperand.StateMachine:
                    RequireResumable(parameter);
                    var machine = EmitLoadInd(operand, 0);
                    ReferenceKinds.Record(machine, ReferenceKind.Pointer);
                    expanded.Add(machine);
                    widened = true;
                    break;

                // The host already holds this under the handle in its cell. The thunk converts it to the declared type.
                case AsyncBuilderOperand.HostValue:
                    var held = EmitLoadInd(operand, 0);
                    ReferenceKinds.Record(held, ReferenceKind.Handle);
                    expanded.Add(held);
                    widened = true;
                    break;

                default:
                    expanded.Add(operand);
                    break;
            }
        }

        return widened ? [.. expanded] : args;
    }

    private void RequireResumable(TypeSignature parameter)
    {
        if (ObjectShapes is not { } shapes) return;
        if (parameter is not ByReferenceTypeSignature
            {
                BaseType: TypeDefOrRefSignature { Type: TypeDefinition machine }
            })
            return;
        if (!shapes.TryGetValue(machine, out var shape)) return;
        if (!shape.DispatchTargets.Contains(TypeShapeBuilder.FallenOverrideSlot)) return;

        throw new UnsupportedIlException(null,
            $"'{machine.Name}' is passed to the host to be resumed but its own resumption kept a CLR body. This "
            + "program cannot allocate one or emit an entry to resume it at.");
    }

    /// <summary>Returns a value as a location of one type keeps it.</summary>
    internal EClassId KeptAs(ITypeDescriptor? location, EClassId value)
    {
        return CorLibScalars.Of(location) is { NarrowsOnStore: true } narrow
            ? EmitTruncate(value, narrow.Bits, narrow.IsSigned)
            : RoundedFor(location, value);
    }

    internal EClassId RoundedFor(ITypeDescriptor? location, EClassId value)
    {
        return CorLibScalars.Of(location) is { RoundsOnStore: true } ? EmitFloatOp(FloatOp.ToSingle, value) : value;
    }

    internal EClassId EmitFloatOp(FloatOp op, EClassId first, EClassId? second = null)
    {
        var operation = EmitConst(Value.I64((long)op));
        var right = second ?? EmitConst(Value.F64(0));
        var call = Graph.Add(new ENode(ENodeOp.Syscall, [operation, first, right, Effect],
            aux: Boundary.FloatArithmetic));
        Effect = call;
        return call;
    }

    internal EClassId EmitCheckFinite(EClassId value)
    {
        if (!DisableChecks)
        {
            var finite = EmitFloatOp(FloatOp.IsFinite, value);
            var notFinite = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), finite]));
            Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [notFinite, Effect],
                aux: (int)SynthesizedFault.Overflow));
        }

        return value;
    }

    internal EClassId EmitLoadString(string literal)
    {
        if (Constants is null)
            throw new InvalidOperationException(
                "A string literal requires a ConstantPool (pass it to the Lifter) to intern it.");
        var index = Constants.Intern(literal);
        var handle = EmitConst(Value.Ref(ConstantPool.ObjectHandleOf(index, Boundary)));

        // The character address is recorded beside the handle and a read of a character needs no host call.
        LiteralRuns[handle] = Constants.AddressOf(Geometry.ConstantClassOrigin, index);
        NoteLiteralRunLength(LiteralRuns[handle], literal.Length);

        return handle;
    }

    internal EClassId EmitCallVirt(VirtualCallInfo info, int receiverType, EClassId[] args)
    {
        if (receiverType != Lifter.UnknownType && TypeShapes.TryGetValue(receiverType, out var shape))
        {
            var concrete = info.Slot < shape.DispatchTargets.Count
                ? shape.DispatchTargets[info.Slot]
                : TypeShapeBuilder.UnfilledSlot;
            if (concrete == TypeShapeBuilder.UnfilledSlot)
                throw new InvalidOperationException(
                    $"A call on '{shape.Name}' reads dispatch index {info.Slot} but that type fills nothing there.");
            // The slot's override kept a CLR body and has no blob address to call.
            if (concrete == TypeShapeBuilder.FallenOverrideSlot)
                throw new UnsupportedIlException(null,
                    $"A call on '{shape.Name}' resolves to a virtual slot whose override is not in the " +
                    "whole-program blob (it kept a CLR body).");
            var direct = Graph.Add(new ENode(ENodeOp.Call, [.. args, Effect], aux: concrete));
            Effect = direct;
            return direct;
        }

        // The dispatch vector is read through the receiver. A null receiver would read a frame cell and jump to what it
        // contains.
        args[0] = NullChecked(args[0]);

        return EmitCallIndirect(info.ConventionId, args, EmitDispatchSlot(args[0], info.Slot));
    }

    internal EClassId EmitDispatchSlot(EClassId receiver, int slot)
    {
        var codeAddr = Graph.Add(new ENode(ENodeOp.Load, [receiver, Effect],
            aux: Geometry.DispatchPlace(slot)));
        Effect = codeAddr;
        return codeAddr;
    }

    internal EClassId EmitCallIndirect(int conventionId, EClassId[] args, EClassId codeAddr)
    {
        var call = Graph.Add(new ENode(ENodeOp.CallVirt, [.. args, codeAddr, Effect], aux: conventionId));
        Effect = call;
        return call;
    }

    internal EClassId EmitFrameworkIsInst(int typeIndex, EClassId reference)
    {
        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        return Graph.Add(new ENode(ENodeOp.Select,
            [EmitFrameworkTypeTest(typeIndex, reference), reference, nullRef]));
    }

    /// <summary>Lowers <c>isinst</c> against a framework type that a type of the module also satisfies.</summary>
    internal EClassId EmitMixedIsInst(
        int typeIndex, IReadOnlyList<int> ownKeys, EClassId reference, bool keyed = false)
    {
        return EmitHostOrEngineIsInst(typeIndex, reference,
            nullRef => ownKeys.Count == 0 ? nullRef : EmitIsInst(ownKeys, reference, keyed));
    }

    /// <summary>
    ///     Lowers <c>isinst</c> for a framework type when every engine array reaching the test gets the same result.
    /// </summary>
    internal EClassId EmitArrayIsInst(int typeIndex, bool arraysPass, EClassId reference)
    {
        return EmitHostOrEngineIsInst(typeIndex, reference, nullRef => arraysPass ? reference : nullRef);
    }

    // The host decides for an object it holds and the engine's result decides the rest.
    private EClassId EmitHostOrEngineIsInst(int typeIndex, EClassId reference, Func<EClassId, EClassId> engine)
    {
        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        var held = EmitIsHostObject(reference);
        var hosts = Graph.Add(new ENode(ENodeOp.Select,
            [EmitFrameworkTypeTest(typeIndex, reference), reference, nullRef]));

        return Graph.Add(new ENode(ENodeOp.Select, [held, hosts, engine(nullRef)]));
    }

    internal EClassId EmitFrameworkCast(int typeIndex, EClassId reference)
    {
        if (DisableChecks) return reference;

        var matched = EmitFrameworkTypeTest(typeIndex, reference);
        var isNull = Graph.Add(new ENode(ENodeOp.Sub,
            [EmitConst(Value.I64(1)), EmitIsNonZero(reference)]));
        var accepted = Graph.Add(new ENode(ENodeOp.Or, [matched, isNull]));
        var rejected = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), accepted]));

        Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [rejected, Effect],
            aux: (int)SynthesizedFault.InvalidCast));

        return reference;
    }

    /// <summary>Raises an invalid cast in place of a step that no run can reach and returns zero.</summary>
    internal EClassId EmitUnreachable()
    {
        Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [EmitConst(Value.I64(1)), Effect],
            aux: (int)SynthesizedFault.InvalidCast));

        return EmitConst(Value.I64(0));
    }

    internal EClassId EmitMixedCast(
        int typeIndex, IReadOnlyList<int> ownKeys, EClassId reference, bool keyed = false)
    {
        return DisableChecks
            ? reference
            : EmitCastTo(EmitMixedIsInst(typeIndex, ownKeys, reference, keyed), reference);
    }

    internal EClassId EmitArrayCast(int typeIndex, bool arraysPass, EClassId reference)
    {
        return DisableChecks ? reference : EmitCastTo(EmitArrayIsInst(typeIndex, arraysPass, reference), reference);
    }

    // A null reference and one that the test kept both pass.
    private EClassId EmitCastTo(EClassId tested, EClassId reference)
    {
        var matched = EmitIsNonZero(tested);
        var rejected = Graph.Add(new ENode(ENodeOp.And,
            [EmitIsNonZero(reference), Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), matched]))]));

        Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [rejected, Effect],
            aux: (int)SynthesizedFault.InvalidCast));

        return reference;
    }

    private EClassId EmitPasses(TypeQuestion question, EClassId stored)
    {
        var product = Graph.Add(new ENode(ENodeOp.Mul, [stored, EmitConst(Value.I64(question.Factor))]));
        var moved = Graph.Add(new ENode(ENodeOp.Add, [product, EmitConst(Value.I64(question.Addend))]));

        return EmitUnsignedLessValue(moved, EmitConst(Value.I64(question.Limit)));
    }

    // A header contains only the value's own type key and a test against an interface or base class takes one compare
    // per type below it.
    private EClassId EmitDiffers(IReadOnlyList<int> acceptedTypeIds, EClassId stored)
    {
        EClassId? unmatched = null;
        foreach (var accepted in acceptedTypeIds)
        {
            var keyConst = EmitConst(Value.I64(Geometry.TagFor(accepted)));
            var difference = Graph.Add(new ENode(ENodeOp.Sub, [stored, keyConst]));
            var differs = EmitIsNonZero(difference);

            unmatched = unmatched is { } sofar
                ? Graph.Add(new ENode(ENodeOp.And, [sofar, differs]))
                : differs;
        }

        return unmatched!.Value;
    }

    internal EClassId EmitTypeInitializerOnce(TypeInitializerOp op, EClassId guard)
    {
        var call = Graph.Add(new ENode(ENodeOp.Syscall,
            [EmitConst(Value.I64((long)op)), guard, Effect],
            aux: Boundary.TypeInitializerOnce));
        Effect = call;
        return call;
    }

    internal EClassId EmitMethodAddr(int methodIndex)
    {
        return Graph.Add(new ENode(ENodeOp.MethodAddr, [], aux: methodIndex));
    }

    internal EClassId EmitCast(int targetTypeId, EClassId reference)
    {
        return CastGuard(reference, targetTypeId, Geometry.TagOffset);
    }

    internal EClassId EmitCast(IReadOnlyList<int> acceptedTypeIds, EClassId reference, bool keyed = false)
    {
        if (acceptedTypeIds is [var only]) return EmitCast(only, reference);
        if (DisableChecks) return reference;

        // A header contains only the object's own type key and a cast to a base or interface tests every type below it.
        // Null passes.
        var matched = EmitIsNonZero(EmitIsInst(acceptedTypeIds, reference, keyed));
        var rejected = Graph.Add(new ENode(ENodeOp.And,
            [EmitIsNonZero(reference), Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), matched]))]));

        Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [rejected, Effect],
            aux: (int)SynthesizedFault.InvalidCast));

        return reference;
    }

    /// <summary>
    ///     Lowers <c>isinst</c> against types of the module. A keyed test is one that only an object storing its type's
    ///     value, an array or a host object reaches.
    /// </summary>
    internal EClassId EmitIsInst(IReadOnlyList<int> acceptedTypeIds, EClassId reference, bool keyed = false)
    {
        // A host object reads as zero and the header is read from an instance or from null.
        var held = ReferenceKinds.Of(reference) is ReferenceKind.Pointer ? null : (EClassId?)EmitIsHostObject(reference);
        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        var instance = held is { } requested
            ? Graph.Add(new ENode(ENodeOp.Select, [requested, nullRef, reference]))
            : reference;

        var loadedKey = Graph.Add(new ENode(ENodeOp.Load, [instance, Effect], aux: Geometry.TagOffset));
        Effect = loadedKey;

        var returned = keyed && Geometry.QuestionFor(acceptedTypeIds) is { } question
            ? Graph.Add(new ENode(ENodeOp.Select, [EmitPasses(question, loadedKey), reference, nullRef]))
            : Graph.Add(new ENode(ENodeOp.Select, [EmitDiffers(acceptedTypeIds, loadedKey), nullRef, reference]));

        return held is { } holds
            ? Graph.Add(new ENode(ENodeOp.Select, [holds, nullRef, returned]))
            : returned;
    }

    /// <summary>
    ///     Lowers the identity hash of an engine object by folding the reference to 32 bits. A null reference hashes to
    ///     zero.
    /// </summary>
    internal EClassId EmitIdentityHash(EClassId reference)
    {
        var high = EmitBinary(ENodeOp.Shr, reference, EmitConst(Value.I64(32)));
        var folded = EmitTruncate(EmitBinary(ENodeOp.Xor, reference, high), 32, true);
        var present = EmitIsNonZero(
            EmitBinary(ENodeOp.Sub, reference, EmitConst(Value.Ref(Boundary.NullHandle))));

        return Graph.Add(new ENode(ENodeOp.Select, [present, folded, EmitConst(Value.I64(0))]));
    }

    internal EClassId EmitIsHostObject(EClassId reference)
    {
        if (Accepts.HostObjectCheck is { } hostCall)
        {
            var callResult = Graph.Add(new ENode(ENodeOp.Syscall, [reference, Effect], aux: hostCall));
            Effect = callResult;

            return EmitIsNonZero(callResult);
        }

        return EmitIsNonZero(Graph.Add(new ENode(ENodeOp.And, [reference, EmitConst(Value.I64(Boundary.HandleTag))])));
    }

    internal EClassId EmitTypeof(int typeId)
    {
        return EmitConst(Value.I64(Geometry.TagFor(typeId)));
    }

    internal EClassId EmitActivator(ActivatorInfo info)
    {
        var token = ReflectionService.ActivatorTokenFor(
            info.Shape.TypeId, Seed, info.Shape.Layout.Size, info.CtorMethodIndex);

        var baseAddr = AllocShape(info.Shape);
        var call = Graph.Add(new ENode(ENodeOp.Call, [baseAddr, Effect], aux: token.CtorMethodIndex));
        Effect = call;
        return call;
    }

    internal EClassId EmitLoadInd(EClassId pointer, int offset)
    {
        var load = Graph.Add(new ENode(ENodeOp.Load, [pointer, Effect], aux: offset));
        Effect = load;
        return load;
    }

    internal EClassId EmitStoreInd(EClassId pointer, EClassId value, int offset)
    {
        var store = Graph.Add(new ENode(ENodeOp.Store, [pointer, value, Effect], aux: offset));
        Effect = store;
        return store;
    }

    internal EClassId EmitLoadField(EClassId pointer, int offset)
    {
        return EmitLoadInd(pointer, offset);
    }

    internal EClassId EmitStoreField(EClassId pointer, EClassId value, int offset)
    {
        return EmitStoreInd(pointer, value, offset);
    }

    internal EClassId EmitLoadFieldAddr(EClassId pointer, int offset)
    {
        var offsetConst = EmitConst(Value.I64(offset));
        return Graph.Add(new ENode(ENodeOp.Add, [pointer, offsetConst]));
    }

    internal EClassId EmitLoadStatic(int cell)
    {
        return EmitLoadInd(EmitConst(Value.I64(cell)), 0);
    }

    internal EClassId EmitStoreStatic(EClassId value, int cell)
    {
        return EmitStoreInd(EmitConst(Value.I64(cell)), value, 0);
    }

    internal EClassId EmitLoadStaticAddr(int cell)
    {
        return EmitConst(Value.I64(cell));
    }

    internal EClassId EmitNewObject(int size)
    {
        return Alloc(size);
    }

    internal EClassId EmitNewObject(TypeShape shape)
    {
        return AllocShape(shape);
    }

    private EClassId Alloc(int size, long layout = CollectedHeap.AllPositions)
    {
        if (AllocationHostCall is { } hostCall)
            return Taken(EmitConst(Value.I64(size)), hostCall, EmitConst(Value.I64(PackSizeAndLayout(size, layout))));

        // The cursor is a per-thread cell and two threads that allocate at once each bump their own. The limit beside
        // it keeps a thread inside its run.
        var bumpCell = EmitConst(Value.I64(Geometry.HeapCursorCell));

        var oldTop = Graph.Add(new ENode(ENodeOp.Load, [bumpCell, Effect], aux: 0));
        Effect = oldTop;

        var sizeConst = EmitConst(Value.I64(size));
        var newTop = Graph.Add(new ENode(ENodeOp.Add, [oldTop, sizeConst]));

        RaiseIfPastHeap(newTop);

        var store = Graph.Add(new ENode(ENodeOp.Store, [bumpCell, newTop, Effect], aux: 0));
        Effect = store;

        // This VM creates objects, arrays and boxes only here. No pointer originates anywhere else.
        ReferenceKinds.Record(oldTop, ReferenceKind.Pointer);

        return oldTop;
    }

    private EClassId Taken(EClassId size, int hostCall, EClassId requested)
    {
        var oldTop = Graph.Add(new ENode(ENodeOp.Syscall, [requested, Effect], aux: hostCall));
        Effect = oldTop;

        var newTop = Graph.Add(new ENode(ENodeOp.Add, [oldTop, size]));
        RaiseIfPastHeap(newTop);

        ReferenceKinds.Record(oldTop, ReferenceKind.Pointer);

        return oldTop;
    }

    private void RaiseIfPastHeap(EClassId newTop)
    {
        if (DisableChecks) return;

        var limitCell = EmitConst(Value.I64(Geometry.HeapLimitCell));
        var limit = Graph.Add(new ENode(ENodeOp.Load, [limitCell, Effect], aux: 0));
        Effect = limit;

        var past = EmitUnsignedLessValue(limit, newTop);
        Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [past, Effect],
            aux: (int)SynthesizedFault.OutOfMemory));
    }

    private static long PackSizeAndLayout(long size, long layout)
    {
        return size + (layout << CollectedHeap.LayoutShift);
    }

    private static long LayoutOf(TypeShape shape)
    {
        if (shape.ReferenceCells is not { } cells) return CollectedHeap.AllPositions;
        if (cells.Count == 0) return CollectedHeap.NoReferences;

        var mask = CollectedHeap.MaskFlag;
        foreach (var cell in cells) mask |= 1L << Math.Min(cell, CollectedHeap.MaskPositions);

        return mask;
    }

    private EClassId AllocShape(TypeShape shape)
    {
        var baseAddr = Alloc(shape.Layout.Size, LayoutOf(shape));

        if (!shape.Layout.IsPolymorphic)
            return baseAddr;

        // Every slot is written into the object's header here. A slot without a blob address cannot be written.
        for (var i = 0; i < shape.DispatchTargets.Count; i++)
            if (shape.DispatchTargets[i] == TypeShapeBuilder.FallenOverrideSlot)
                throw new UnsupportedIlException(null,
                    $"'{shape.Name}' cannot be allocated in the whole-program blob: its virtual slot {i} " +
                    "resolves to an override that kept a CLR body.");

        var key = Geometry.TagFor(shape.TypeId);
        var keyConst = EmitConst(Value.I64(key));
        Effect = Graph.Add(new ENode(ENodeOp.Store, [baseAddr, keyConst, Effect], aux: Geometry.TagOffset));

        for (var i = 0; i < shape.DispatchTargets.Count; i++)
        {
            if (shape.DispatchTargets[i] == TypeShapeBuilder.UnfilledSlot) continue;

            var addr = Graph.Add(new ENode(ENodeOp.MethodAddr, [], aux: shape.DispatchTargets[i]));
            Effect = Graph.Add(new ENode(ENodeOp.Store, [baseAddr, addr, Effect],
                aux: Geometry.DispatchPlace(i)));
        }

        return baseAddr;
    }

    internal EClassId NullChecked(EClassId reference)
    {
        if (DisableChecks)
            return reference;
        var check = Graph.Add(new ENode(ENodeOp.NullCheck, [reference, Effect]));
        Effect = check;
        return check;
    }

    private EClassId BoundsCheck(EClassId index, EClassId length,
        SynthesizedFault fault = SynthesizedFault.IndexOutOfRange)
    {
        if (DisableChecks)
            return index;
        var check = Graph.Add(new ENode(ENodeOp.BoundsCheck, [index, length, Effect], aux: (int)fault));
        Effect = check;
        return check;
    }

    internal EClassId EmitLdElem(EClassId array, EClassId index, int? widthBits = null, bool signed = true)
    {
        array = NullChecked(array);
        var length = EmitLoadInd(array, Geometry.ArrayLengthPlace);
        var checkedIndex = BoundsCheck(index, length);

        // A one-byte access only reads an array of a one-byte element. Its width therefore agrees with the type that
        // the allocation packed by.
        if (widthBits == OneByteBits && Elements.PacksOneByte) return LoadPacked(array, checkedIndex, signed);

        var loaded = EmitLoadInd(ElementAddress(array, checkedIndex), 0);
        return widthBits is { } bits ? EmitTruncate(loaded, bits, signed) : loaded;
    }

    internal EClassId EmitLdElemA(EClassId array, EClassId index, int cellsPerElement = 1)
    {
        array = NullChecked(array);
        var length = EmitLoadInd(array, Geometry.ArrayLengthPlace);
        var checkedIndex = BoundsCheck(index, length);
        return ElementAddress(array, checkedIndex, cellsPerElement);
    }

    internal void EmitStElem(EClassId array, EClassId index, EClassId value, int? widthBits = null,
        bool signed = true)
    {
        array = NullChecked(array);
        var length = EmitLoadInd(array, Geometry.ArrayLengthPlace);
        var checkedIndex = BoundsCheck(index, length);
        if (widthBits == OneByteBits && Elements.PacksOneByte)
        {
            StorePacked(array, checkedIndex, value);
            return;
        }

        var narrowed = widthBits is { } bits ? EmitTruncate(value, bits, signed) : value;
        EmitStoreInd(ElementAddress(array, checkedIndex), narrowed, 0);
    }

    internal (EClassId Pointer, EClassId Length) EmitSpanNew(EClassId length)
    {
        var arrayBase = EmitNewArr(length, 1, CollectedHeap.NoReferences);
        var elementBase = EmitConst(Value.I64(Geometry.ArrayElementBase));
        var pointer = Graph.Add(new ENode(ENodeOp.Add, [arrayBase, elementBase]));
        return (pointer, length);
    }

    internal EClassId EmitSpanGet(EClassId pointer, EClassId length, EClassId index)
    {
        var checkedIndex = BoundsCheck(index, length);
        var elementAddr = Graph.Add(new ENode(ENodeOp.Add, [pointer, checkedIndex]));
        return EmitLoadInd(elementAddr, 0);
    }

    internal void EmitSpanSet(EClassId pointer, EClassId length, EClassId index, EClassId value)
    {
        var checkedIndex = BoundsCheck(index, length);
        var elementAddr = Graph.Add(new ENode(ENodeOp.Add, [pointer, checkedIndex]));
        EmitStoreInd(elementAddr, value, 0);
    }

    private EClassId CastGuard(EClassId reference, int targetTypeId, int keyOffset)
    {
        if (DisableChecks) return reference;
        var key = Geometry.KeyOf(targetTypeId);
        var check = Graph.Add(new ENode(
            ENodeOp.CastCheck, [reference, Effect], Value.I64(key), keyOffset));
        Effect = check;
        return check;
    }
}
