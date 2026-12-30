using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Front.Cil;

/// <summary>The lowering steps that need metadata and are shared by both CIL drivers.</summary>
internal sealed class MetadataBoundLowering
{
    private readonly LiftCore _core;
    private readonly MethodDefinition? _method;
    private readonly Func<CilInstruction?, string, Exception> _unsupported;
    private HashSet<string>? _madeDelegates;

    public MetadataBoundLowering(
        LiftCore core, MethodDefinition? method, Func<CilInstruction?, string, Exception> unsupported)
    {
        _core = core;
        _method = method;
        _unsupported = unsupported;
    }

    internal ExternalCallInfo ResolveExternalCall(IMethodDescriptor descriptor, CilInstruction? instruction,
        IReadOnlySet<MethodDefinition>? outbound = null, HostHolderOperands? held = null)
    {
        if (SerializerReads.Refusal(descriptor, _method) is { } read)
            throw _unsupported(instruction, $"Could not resolve external call to '{descriptor.FullName}': {read}");

        try
        {
            var bound = outbound is { Count: > 0 }
                        && OwnDefinitions.FindMethod(descriptor) is { } kept
                        && outbound.Contains(kept)
                ? ExternalBinder.ResolveSameModule(descriptor, _core.Accepts.HolderTypes)
                : ExternalBinder.Resolve(descriptor, held ?? HostHolderOperands.None, _core.Accepts.HolderTypes);

            return _core.Accepts.HolderTypes.GetOrdinal is not null && CallsDirectly(instruction, descriptor)
                ? bound with { Reference = bound.Reference with { Directly = true } }
                : bound;
        }
        catch (NotSupportedException ex) when (ex is not UnsupportedIlException)
        {
            throw _unsupported(instruction,
                $"Could not resolve external call to '{descriptor.FullName}': {ex.Message}");
        }
    }

    private static bool CallsDirectly(CilInstruction? instruction, IMethodDescriptor callee)
    {
        if (instruction?.OpCode.Code != CilCode.Call || callee.Signature is not { HasThis: true }) return false;

        callee.Resolve((callee as IModuleProvider)?.ContextModule?.RuntimeContext, out var resolved);

        return resolved is { IsVirtual: true, DeclaringType.IsValueType: false };
    }

    internal void TruncateCallArgs(IMethodDescriptor callee, EClassId[] args, Width[] argWidths,
        CilInstruction instruction)
    {
        if (callee.Signature is { } signature) TruncateCallArgs(signature, args, argWidths, instruction);
    }

    internal void TruncateCallArgs(MethodSignature signature, EClassId[] args, Width[] argWidths,
        CilInstruction instruction)
    {
        var passed = PassedParameterTypes(signature);
        for (var i = 0; i < args.Length && i < passed.Count; i++)
        {
            if (passed[i] is not { } paramType) continue;
            if (WidthInference.BoundaryTruncateSigned(paramType, argWidths[i]) is not { } signed) continue;
            args[i] = _core.EmitTruncate(args[i], 32, signed);
            _core.RecordProvenance(args[i], instruction);
        }
    }

    private static List<TypeSignature?> PassedParameterTypes(MethodSignature signature)
    {
        List<TypeSignature?> passed = [];
        if (signature.HasThis) passed.Add(null);

        foreach (var parameter in signature.ParameterTypes)
        {
            if (StructFieldAccess.StructTypeOf(parameter) is not { } leafStruct)
            {
                passed.Add(parameter);
                continue;
            }

            var leaves = StructFieldAccess.LeafFields(StructShape.FromTypeDefinitionRecursive(leafStruct)).Count();
            for (var leaf = 0; leaf < leaves; leaf++)
                passed.Add(null);
        }

        return passed;
    }

    internal bool TryLowerTypeInitializerGuard(CilInstruction instruction, EClassId[] args, out EClassId result)
    {
        result = default;
        if (instruction.OpCode.Code != CilCode.Call) return false;
        if (instruction.Operand is not IMethodDescriptor callee) return false;
        if (callee.DeclaringType?.IsTypeOf(typeof(TypeInitializerGuard).Namespace, nameof(TypeInitializerGuard)) != true) return false;

        var op = callee.Name?.ToString() switch
        {
            nameof(TypeInitializerGuard.Begin) => TypeInitializerOp.Begin,
            nameof(TypeInitializerGuard.End) => TypeInitializerOp.End,
            _ => (TypeInitializerOp?)null
        };
        if (op is not { } operation) return false;

        if (args.Length != 1)
            throw new UnsupportedIlException(instruction,
                "This type initializer guard call was not emitted by this compiler because such a call takes exactly "
                + "the guard id.");

        result = _core.EmitTypeInitializerOnce(operation, args[0]);
        return true;
    }

    internal bool TryLowerRunValue(CilInstruction instruction, out EClassId result)
    {
        result = default;
        if (instruction is not { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { DeclaringType: { } owner } }
            || !owner.IsTypeOf(typeof(RunValue).Namespace, nameof(RunValue)))
            return false;

        result = _core.EmitTypeInitializerOnce(TypeInitializerOp.Draw, _core.EmitConst(Value.I64(0)));

        return true;
    }

    /// <summary>Lowers <c>sizeof</c> to the constant number of bytes .NET gives the named type.</summary>
    internal EClassId LowerSizeOf(CilInstruction instruction)
    {
        if (instruction.Operand is not ITypeDefOrRef named)
            throw _unsupported(instruction, "A sizeof with no type operand is not supported.");
        if (HostLayout.SizeOf(named) is not { } bytes)
            throw _unsupported(instruction,
                $"The size of '{named.FullName}' is not supported because it depends on a layout the metadata does not "
                + "fix.");

        return _core.EmitConst(Value.I64(bytes));
    }

    internal EClassId LowerLdftn(CilInstruction instruction, IMethodDescriptor callee,
        Func<IMethodDescriptor, int?>? internalCallee, ConventionPlan? conventions,
        IDictionary<EClassId, IMethodDescriptor>? methodAddressOf)
    {
        if (internalCallee?.Invoke(callee) is not int index)
            throw _unsupported(instruction,
                $"ldftn of {callee.FullName} is not supported because a method outside the whole-program blob has no "
                + "code address.");

        RequireIndirectlyCallable(instruction, callee.Signature, conventions, "ldftn", callee.FullName);

        // Recorded so that a delegate built from this address can find its method.
        var address = _core.EmitMethodAddr(index);
        if (methodAddressOf is not null) methodAddressOf[address] = callee;
        return address;
    }

    internal EClassId LowerLdvirtftn(CilInstruction instruction, IMethodDescriptor callee, EClassId receiver,
        ConventionPlan? conventions)
    {
        if (conventions?.VirtualCallFor(callee) is not VirtualCallInfo info)
            throw _unsupported(instruction,
                $"ldvirtftn of {callee.FullName} has no whole-program dispatch table entry (not a user "
                + "virtual).");

        RequireIndirectlyCallable(instruction, callee.Signature, conventions, "ldvirtftn", callee.FullName);
        return _core.EmitDispatchSlot(_core.NullChecked(receiver), info.Slot);
    }

    internal EClassId LowerCalli(CilInstruction instruction, EClassId[] operands, Width[] operandWidths,
        ConventionPlan? conventions)
    {
        if (instruction.Operand is not StandAloneSignature { Signature: MethodSignature signature })
            throw _unsupported(instruction, "A calli with no method signature operand is not supported.");
        if (conventions?.IndirectCallFor(signature) is not IndirectCallInfo info)
            throw _unsupported(instruction,
                $"calli through '{signature}' reaches no method of this program because no ldftn or ldvirtftn takes "
                + "the address of a method with that signature.");
        if (operands.Length != info.ArgCount + 1)
            throw _unsupported(instruction,
                $"calli through '{signature}' received {operands.Length} stack operands where the "
                + $"signature marshals {info.ArgCount} arguments and one code address.");

        RequireIndirectlyCallable(instruction, signature, conventions, "calli", signature.ToString());

        var args = operands[..^1];
        TruncateCallArgs(signature, args, operandWidths[..^1], instruction);
        return _core.EmitCallIndirect(info.ConventionId, args, operands[^1]);
    }

    private EClassId LowerDelegateCreation(CilInstruction instruction, IMethodDescriptor ctor, EClassId[] args,
        IDictionary<EClassId, IMethodDescriptor>? methodAddressOf)
    {
        if (args.Length != DelegateShape.Cells)
            throw _unsupported(instruction,
                $"A newobj of the delegate '{ctor.DeclaringType?.FullName}' takes {args.Length} arguments but only a "
                + "target and a code address are supported.");

        if (methodAddressOf is null
            || !methodAddressOf.TryGetValue(args[DelegateShape.AddressCell], out var target))
            throw _unsupported(instruction,
                $"A newobj of the delegate '{ctor.DeclaringType?.FullName}' receives a code address this compile "
                + "cannot trace back to a method. It cannot tell whether the target takes a receiver.");

        if (target.Signature is not { HasThis: true })
            throw _unsupported(instruction,
                $"A delegate over the static method '{target.FullName}' is not yet supported. Use a lambda instead.");

        var typed = DelegateTypeNumbers.TryGetNumber(instruction, out var number);
        var allocated = _core.EmitNewObject(typed ? DelegateShape.TypedCells : DelegateShape.Cells);
        _core.EmitStoreField(allocated, args[DelegateShape.TargetCell], DelegateShape.TargetCell);
        _core.EmitStoreField(allocated, args[DelegateShape.AddressCell], DelegateShape.AddressCell);
        if (typed) _core.EmitStoreField(allocated, _core.EmitConst(Value.I64(number)), DelegateShape.TypeCell);

        return allocated;
    }

    private EClassId LowerDelegateInvoke(CilInstruction instruction, IMethodDescriptor callee, EClassId[] args,
        Width[] argWidths, ConventionPlan? conventions)
    {
        if (args.Length < 1)
            throw _unsupported(instruction, "An invoke through a delegate with no delegate is not supported.");

        var signature = DelegateShape.InvokeSignature(callee);

        RequireIndirectlyCallable(instruction, signature, conventions, "invoke", callee.FullName);

        if (conventions?.IndirectCallFor(signature) is not { } indirect)
            throw _unsupported(instruction,
                $"An invoke of '{callee.DeclaringType?.FullName}' has no method to call because no method of its "
                + "signature has its address taken in this program.");

        TruncateCallArgs(signature!, args, argWidths, instruction);

        var pair = _core.NullChecked(args[0]);
        var target = _core.EmitLoadField(pair, DelegateShape.TargetCell);
        var address = _core.EmitLoadField(pair, DelegateShape.AddressCell);

        EClassId[] callArgs = [target, .. args[1..]];

        return _core.EmitCallIndirect(indirect.ConventionId, callArgs, address);
    }

    private void RequireIndirectlyCallable(CilInstruction instruction, MethodSignature? signature,
        ConventionPlan? conventions, string opcode, string? subject)
    {
        if (signature is null)
            throw _unsupported(instruction, $"An {opcode} whose signature cannot be read is not supported.");

        if (opcode == "calli")
            foreach (var parameter in signature.ParameterTypes)
                if (StructFieldAccess.StructTypeOf(parameter) is not null
                    || StructFieldAccess.ByRefStructTypeOf(parameter) is not null)
                    throw _unsupported(instruction,
                        $"calli of '{subject}' takes '{parameter.FullName}' by value and a calli cannot pass that "
                        + "type.");

        if (StructFieldAccess.StructReturnNeedsBuffer(signature.ReturnType))
            throw _unsupported(instruction,
                $"{opcode} of '{subject}' returns the struct '{signature.ReturnType?.FullName}' through a hidden "
                + "buffer argument. An indirect call cannot derive that argument from a signature.");

        if (conventions?.IndirectCallFor(signature) is null)
            throw _unsupported(instruction,
                $"{opcode} of '{subject}' names a shape with no whole-program convention class.");
    }

    // An invoke of a shape with no constructed type and no address-taken target is never reached.
    private bool IsUnmadeEngineInvoke(IMethodDescriptor callee, EClassId[] args, ConventionPlan? conventions)
    {
        if (conventions is null || args.Length == 0 || _core.ReferenceKinds.Of(args[0]) != ReferenceKind.Pointer)
            return false;
        if (callee.Name?.ToString() != DelegateShape.InvokeName
            || (callee.DeclaringType as ITypeDefOrRef)?.ToTypeSignature(false) is not { } owner
            || !PassedDelegates.IsDelegate(owner))
            return false;

        return !DelegateShape.IsInvoke(callee, conventions.ConstructedDelegates)
               || DelegateShape.InvokeSignature(callee) is not { } signature
               || conventions.IndirectCallFor(signature) is null;
    }

    internal EClassId LowerCallVirt(CilInstruction instruction, IMethodDescriptor callee, EClassId[] args,
        Width[] argWidths, ConventionPlan? conventions, IReadOnlyDictionary<EClassId, int> concreteType,
        Func<CilInstruction, EClassId[], Width[], EClassId> plainCall,
        Func<int, IMethodDescriptor, int?>? interfaceImplementationOf = null)
    {
        if (IsUnmadeEngineInvoke(callee, args, conventions)) return _core.EmitUnreachable();

        // A delegate's invoke has no dispatch table entry: it calls the address the delegate contains.
        if (DelegateShape.IsInvoke(callee, conventions?.ConstructedDelegates))
        {
            // A delegate of a type passed to the host may be a host delegate.
            if (_core.Accepts.HolderTypes.HasDelegateEntry(callee.DeclaringType?.FullName))
            {
                var kind = _core.ReferenceKinds.Of(args[0]);
                if (kind == ReferenceKind.Handle) return plainCall(instruction, args, argWidths);

                if (kind != ReferenceKind.Pointer)
                    throw _unsupported(instruction,
                        $"An invoke of '{callee.DeclaringType?.FullName}' cannot distinguish a delegate this program "
                        + "made from a host delegate because the program passes delegates of that type to the host as "
                        + "objects.");
            }

            return LowerDelegateInvoke(instruction, callee, args, argWidths, conventions);
        }

        // Only this machine can make a framework delegate over a program struct. Where the program makes none, an
        // invoke raises as it would on null.
        if (IsUnmadeDelegateInvoke(callee))
        {
            _core.NullChecked(args[0]);

            return _core.EmitConst(Value.I64(0));
        }

        // A struct wider than a cell is returned through a buffer that only the buffered lowering below passes.
        if (!MetadataFacts.IsPlainCall(callee, conventions)
            && StructFieldAccess.StructReturnNeedsBuffer(callee.Signature?.ReturnType))
            throw _unsupported(instruction,
                $"callvirt of '{callee.FullName}' is not supported because it returns the struct "
                + $"'{callee.Signature?.ReturnType?.FullName}' through a hidden buffer argument.");

        var implementation = ProvenImplementation(callee, args, concreteType, interfaceImplementationOf);
        if (implementation is null && MetadataFacts.IsPlainCall(callee, conventions))
            return plainCall(instruction, args, argWidths);

        TruncateCallArgs(callee, args, argWidths, instruction);

        return Dispatch(instruction, callee, args, implementation, conventions, concreteType);
    }

    /// <summary>
    ///     Lowers a <c>callvirt</c> that returns a struct through a buffer. The arguments must already be flattened,
    ///     narrowed and followed by the buffer's address.
    /// </summary>
    internal EClassId LowerBufferedCallVirt(CilInstruction instruction, IMethodDescriptor callee, EClassId[] args,
        ConventionPlan? conventions, IReadOnlyDictionary<EClassId, int> concreteType,
        Func<int, IMethodDescriptor, int?>? interfaceImplementationOf)
    {
        var implementation = ProvenImplementation(callee, args, concreteType, interfaceImplementationOf);

        return Dispatch(instruction, callee, args, implementation, conventions, concreteType);
    }

    // A call through a framework interface goes to the host unless the receiver's concrete type is proven.
    private static int? ProvenImplementation(IMethodDescriptor callee, EClassId[] args,
        IReadOnlyDictionary<EClassId, int> concreteType, Func<int, IMethodDescriptor, int?>? interfaceImplementationOf)
    {
        return interfaceImplementationOf is not null
               && concreteType.TryGetValue(args[0], out var provenType)
               && provenType != Lifter.UnknownType
            ? interfaceImplementationOf(provenType, callee)
            : null;
    }

    // Bodies kept as CLR code are read too because they could make such a delegate.
    private bool IsUnmadeDelegateInvoke(IMethodDescriptor callee)
    {
        if (callee.Name != DelegateShape.InvokeName
            || callee.DeclaringType is not TypeSpecification { Signature: GenericInstanceTypeSignature delegateType }
            || OwnDefinitions.FindType(delegateType.GenericType) is not null
            || !PassedDelegates.IsDelegate(delegateType)
            || !ExternalBinder.NamesDeclaredStruct(delegateType)
            || _core.Module is not { } module)
            return false;

        _madeDelegates ??= ConventionPlanner.CollectConstructedDelegates(
            [.. module.GetAllTypes().SelectMany(type => type.Methods)]);

        return !DelegateShape.IsInvoke(callee, _madeDelegates);
    }

    private EClassId Dispatch(CilInstruction instruction, IMethodDescriptor callee, EClassId[] args,
        int? implementation, ConventionPlan? conventions, IReadOnlyDictionary<EClassId, int> concreteType)
    {
        // Keeps the null check that the callvirt performed.
        if (implementation is { } direct)
        {
            args[0] = _core.NullChecked(args[0]);

            return _core.EmitCall(direct, args);
        }

        if (conventions?.VirtualCallFor(callee) is not VirtualCallInfo info)
            throw _unsupported(instruction,
                $"callvirt to {callee.FullName} has no whole-program dispatch table entry (not a user virtual).");

        var receiverType = concreteType.TryGetValue(args[0], out var typeId) ? typeId : Lifter.UnknownType;

        return _core.EmitCallVirt(info, receiverType, args);
    }

    internal EClassId? TryLowerTextMember(IMethodDescriptor callee, EClassId[] args)
    {
        if (callee?.DeclaringType?.IsTypeOf("System", "String") != true) return null;
        if (args.Length == 0) return null;

        if (callee.Name?.ToString() == "get_Length" && args.Length == 1
                                                    && _core.TryTextLength(args[0], out var known))
            return known;

        // Reading a character needs an address that only a literal has.
        if (!_core.LiteralRuns.TryGetValue(args[0], out var run)) return null;

        return callee.Name?.ToString() switch
        {
            "get_Chars" when args.Length == 2
                => _core.EmitLdElem(_core.EmitConst(Value.I64(run)), args[1]),
            _ => null
        };
    }

    /// <summary>
    ///     Records that a host call returned a number's decimal text in order to compute its length later.
    /// </summary>
    internal void NoteDecimalText(IMethodDescriptor callee, EClassId[] args, EClassId result)
    {
        if (callee?.Name?.ToString() != "ToString") return;
        if (args.Length != 1) return;
        if (callee.Signature is not { ParameterTypes.Count: 0 }) return;
        var declaring = callee.DeclaringType?.FullName ?? string.Empty;

        if (CorLibScalars.ElementTypeOf(callee.DeclaringType) is not { } kind) return;
        if (kind is not (ElementType.I4 or ElementType.I8 or ElementType.Boolean)) return;
        if (!_core.IsScalarReceiver(args[0], declaring)) return;

        if (kind == ElementType.Boolean) _core.NoteTruthText(result, args[0]);
        else _core.NoteDecimalText(result, args[0], kind == ElementType.I8);
    }

    internal EClassId LowerNewObj(CilInstruction instruction, EClassId[] args,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes, IDictionary<EClassId, int> concreteType,
        Func<TypeDefinition, StructShape> structShapeOf, SpecializedTypes specializedTypes,
        Func<IMethodDescriptor, EClassId, EClassId[], EClassId> runConstructor,
        IDictionary<EClassId, IMethodDescriptor>? methodAddressOf)
    {
        if (instruction.Operand is not IMethodDescriptor ctor)
            throw _unsupported(instruction, "A newobj with no method operand is not supported.");

        // Delegates are handled before the shape checks below because their constructors have no body to run.
        if (DelegateShape.IsDelegateConstructor(ctor))
            return LowerDelegateCreation(instruction, ctor, args, methodAddressOf);

        if (StructFieldAccess.StructCtorTypeOf(ctor) is { } structType)
        {
            // A struct of one cell is a single value. Constructing it yields the argument its constructor stores.
            var structShape = structShapeOf(structType);
            if (structShape is { Size: 1, Fields: [{ Nested: null } only] }
                && ctor is MethodDefinition positional
                && StructFieldAccess.TryTrivialPositionalCtor(positional, structShape, out var ctorStores)
                && StructFieldAccess.LastStoreTo(ctorStores!, only) is { IsZero: false } feeding
                && feeding.ArgIndex - 1 < args.Length)
                return _core.Decode(args[feeding.ArgIndex - 1]);

            throw _unsupported(instruction,
                $"A newobj of the struct '{structType.FullName}' can only be used to read a field directly because a "
                + $"struct of {structShape.Size} cells has no single value here.");
        }

        if (ctor.DeclaringType is TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition ctorOpenDef }
            }
            && ctorOpenDef.IsValueType)
            throw _unsupported(instruction,
                "A newobj naming a constructed value-type generic instantiation's own constructor is not yet "
                + "supported.");

        if (ctor.DeclaringType is TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition refCtorOpenDef } refCtorGi
            }
            && !refCtorOpenDef.IsValueType)
        {
            if (GenericSharing.Specializes(new Instantiation(refCtorOpenDef, [.. refCtorGi.TypeArguments])))
            {
                if (!specializedTypes.TryShapeOf(refCtorOpenDef, [.. refCtorGi.TypeArguments], out var cloneShape)
                    || !specializedTypes.TryCloneOf(refCtorOpenDef, [.. refCtorGi.TypeArguments], out var clone))
                    throw _unsupported(instruction,
                        $"A newobj naming '{refCtorOpenDef.FullName}' constructed at arguments this compile "
                        + "built no specialized clone for cannot be allocated.");

                if (clone.Methods.FirstOrDefault(candidate =>
                        candidate.IsConstructor && !candidate.IsStatic
                                                && candidate.Parameters.Count ==
                                                (ctor.Signature?.ParameterTypes.Count ?? -1))
                    is not { } cloneCtor)
                    throw _unsupported(instruction,
                        $"A newobj of '{refCtorOpenDef.FullName}' names a constructor its specialized "
                        + "clone does not carry.");

                // Triviality is checked first because a constructor that only chains never runs its base.
                var runsSpecializedCtor = !GenericSharing.IsTrivialConstructor(cloneCtor);
                if (runsSpecializedCtor && !GenericSharing.BaseCallIsRunnable(cloneCtor))
                    throw _unsupported(instruction,
                        $"'{refCtorOpenDef.FullName}' has a constructor that passes its state to a framework base and "
                        + "this compiler does not dissolve that type.");

                var specializedAllocated = _core.EmitNewObject(cloneShape);
                concreteType[specializedAllocated] = cloneShape.TypeId;
                BoxFrameworkValues(clone, specializedAllocated, objectShapes);

                return runsSpecializedCtor
                    ? runConstructor(cloneCtor, specializedAllocated, args)
                    : specializedAllocated;
            }

            // Only a trivial constructor is accepted because the fields of a shared instantiation are typed by
            // parameters.
            var refCtorDef = refCtorOpenDef.Methods.FirstOrDefault(candidate =>
                candidate.IsConstructor && !candidate.IsStatic
                                        && candidate.Parameters.Count == (ctor.Signature?.ParameterTypes.Count ?? -1));
            if (refCtorDef is null || !GenericSharing.IsTrivialConstructor(refCtorDef))
                throw _unsupported(instruction,
                    "A newobj naming a constructed reference-type generic instantiation's own non-trivial constructor "
                    + "is not yet supported.");

            if (objectShapes.TryGetValue(refCtorOpenDef, out var sharedCtorShape))
            {
                var sharedAllocated = _core.EmitNewObject(sharedCtorShape);
                concreteType[sharedAllocated] = sharedCtorShape.TypeId;
                return sharedAllocated;
            }

            throw _unsupported(instruction,
                $"No TypeShape was supplied for the shared open generic '{refCtorOpenDef.FullName}'.");
        }

        if (ctor.DeclaringType is TypeDefinition declaring && objectShapes.TryGetValue(declaring, out var shape))
        {
            // The allocation already writes the field defaults and the dispatch vector. A trivial constructor adds
            // nothing.
            if (OwnDefinitions.FindMethod(ctor) is not { } ctorBody)
                throw _unsupported(instruction,
                    $"A newobj of '{declaring.FullName}' names a constructor this compile cannot "
                    + "resolve to a body.");

            // Triviality is checked first because a constructor that only chains never runs its base.
            var runsCtor = !GenericSharing.IsTrivialConstructor(ctorBody);
            if (runsCtor && !GenericSharing.BaseCallIsRunnable(ctorBody))
                throw _unsupported(instruction,
                    $"'{declaring.FullName}' has a constructor that passes its state to a framework base and this "
                    + "compiler does not dissolve that type.");

            var allocated = _core.EmitNewObject(shape);
            concreteType[allocated] = shape.TypeId;
            BoxFrameworkValues(declaring, allocated, objectShapes);

            return runsCtor
                ? runConstructor(ctorBody, allocated, args)
                : allocated;
        }

        return _core.EmitExternalCall(
            ResolveExternalCall(ctor, instruction, null, _core.HostOperandsOf(ctor, args, concreteType)),
            args);
    }

    private void BoxFrameworkValues(
        TypeDefinition made, EClassId allocated, IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        if (!_core.Accepts.BoxFrameworkValueInPlace || _core.Module is not { } module) return;

        for (var level = made; level is not null; level = level.BaseType as TypeDefinition)
        {
            if (!objectShapes.TryGetValue(level, out var shape)) continue;

            foreach (var field in level.Fields)
                if (WrittenFrameworkValues.IsWritten(module, field) && field.Signature?.FieldType is { } held)
                    _core.EmitStoreInd(
                        allocated, LowerDefaultBox(held), shape.Layout.FieldOffset(field.Name!.ToString()));
        }
    }

    internal EClassId LowerDefaultBox(TypeSignature held)
    {
        var module = _core.Module
                     ?? throw new InvalidOperationException(
                         "A box needs a member of a module but this lowering has no module.");
        var creates = module.DefaultImporter.ImportMethod(
            typeof(Activator).GetMethod(nameof(Activator.CreateInstance), Type.EmptyTypes)
            ?? throw new InvalidOperationException("Activator.CreateInstance() was not found."));
        var made = new MethodSpecification(
            (IMethodDefOrRef)creates,
            new GenericInstanceMethodSignature(new[] { module.DefaultImporter.ImportTypeSignature(held) }));

        return _core.EmitExternalCall(ResolveExternalCall(made, null), []);
    }

    internal EClassId InitialParamFieldValue(int[] flatArgLayout, int physicalIndex, StructShape shape,
        string dottedPath)
    {
        var flatIndex = FlatArgumentSlots.Of(flatArgLayout, physicalIndex)
                        + StructFieldAccess.LeafFieldIndex(shape, dottedPath);
        return _core.EmitParam(flatIndex);
    }

    internal CilLocalVariable LocalOperand(CilInstruction instruction)
    {
        return instruction.Operand is CilLocalVariable local
            ? local
            : throw _unsupported(instruction,
                "A local-variable instruction with an unexpected operand is not supported.");
    }

    internal bool IsFolded(CilInstruction instruction)
    {
        return IsFolded(instruction, out _);
    }

    internal bool IsFolded(CilInstruction instruction, out Value constant)
    {
        if (instruction.Operand is FieldDefinition field)
            return _core.Statics.TryFold(field, out constant);
        constant = default;
        return false;
    }

    internal int StaticOffset(CilInstruction instruction)
    {
        if (instruction.Operand is not IFieldDescriptor field)
            throw _unsupported(instruction, "A static field access with no field operand is not supported.");
        if (field is FieldDefinition definition && _core.Statics.TryCell(definition, out var cell))
            return cell;
        if (field is FieldDefinition threadStatic && FrameworkTypes.IsThreadStatic(threadStatic))
            throw _unsupported(instruction,
                $"Static field {field.FullName} gets no cell because it is thread static and this VM gives every "
                + "thread one static band.");
        throw _unsupported(instruction,
            $"Static field {field.FullName} is not in this program's compile-time static layout"
            + (field is FieldDefinition left && _core.Statics.GetNoCellReason(left) is { Length: > 0 } why ? $": {why}." : "."));
    }

    internal int FieldOffset(CilInstruction instruction, IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        Func<TypeDefinition, StructShape> structShapeOfType,
        Func<Instantiation, StructShape> structShapeOfInstantiation, SpecializedTypes specializedTypes)
    {
        if (instruction.Operand is not IFieldDescriptor field)
            throw _unsupported(instruction, "A field access with no field operand is not supported.");
        if (field.DeclaringType is TypeDefinition declaringStruct && declaringStruct.IsValueType)
            // AnyFieldOf also resolves the ldflda of an intermediate nested field.
            return StructFieldAccess.AnyFieldOf(structShapeOfType(declaringStruct), instruction)?.Offset
                   ?? throw _unsupported(instruction,
                       $"Field {field.FullName} does not resolve within its own struct's shape.");
        // A field of a constructed value-type generic is resolved against the instantiation's own substituted shape.
        if (field.DeclaringType is TypeSpecification { Signature: { } fieldDeclaringSig }
            && StructFieldAccess.GenericStructInstantiationOf(fieldDeclaringSig) is { } instantiation)
            return StructFieldAccess.AnyFieldOf(structShapeOfInstantiation(instantiation), instruction)?.Offset
                   ?? throw _unsupported(instruction,
                       $"Field {field.FullName} does not resolve within its own generic instantiation's shape.");
        // TypeShapeBuilder packs fields in declaration order and would break the union of an explicit layout class. It
        // shapes every type outside any per-method fallback and csc emits explicit layout RVA holders of its own.
        var explicitLayoutClass = field.DeclaringType switch
        {
            TypeDefinition { IsValueType: false } declaringClass => declaringClass,
            TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition openClass }
            } when !openClass.IsValueType => openClass,
            _ => null
        };
        if (explicitLayoutClass is { IsExplicitLayout: true })
            throw _unsupported(instruction,
                $"Field {field.FullName} is declared on explicit-layout class '{explicitLayoutClass.FullName}' and "
                + "that is not supported. The [FieldOffset] layout of a reference type is not honored.");

        // A field of a generic class instantiation must follow the same sharing decision as LowerNewObj.
        if (field.DeclaringType is TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition refFieldOpenDef } refFieldGi
            }
            && !refFieldOpenDef.IsValueType)
        {
            if (GenericSharing.Specializes(new Instantiation(refFieldOpenDef, [.. refFieldGi.TypeArguments])))
                return specializedTypes.TryShapeOf(
                    refFieldOpenDef, [.. refFieldGi.TypeArguments], out var cloneFieldShape)
                    ? cloneFieldShape.Layout.FieldOffset(field.Name!.ToString())
                    : throw _unsupported(instruction,
                        $"Field {field.FullName} is declared on a constructed generic instantiation this "
                        + "compile built no specialized clone for.");
            return objectShapes.TryGetValue(refFieldOpenDef, out var sharedFieldShape)
                ? sharedFieldShape.Layout.FieldOffset(field.Name!.ToString())
                : throw _unsupported(instruction,
                    $"No TypeShape was supplied for the shared open generic declaring {field.FullName}.");
        }

        if (field.DeclaringType is not TypeDefinition declaring || !objectShapes.TryGetValue(declaring, out var shape))
            throw _unsupported(instruction, $"No TypeShape was supplied for field {field.FullName}'s declaring type.");
        return shape.Layout.FieldOffset(field.Name!.ToString());
    }
}
