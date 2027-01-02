using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm.Syscalls;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private readonly IReadOnlySet<MethodDefinition> _outboundInternalCallees;

    private IReadOnlySet<CilInstruction>? _ownedBuilders;

    private IReadOnlyDictionary<CilInstruction, MethodDefinition>? _objectOverrides;

    private IReadOnlyDictionary<CilInstruction, ITypeDefOrRef>? _constrainedCalls;

    private IReadOnlySet<CilInstruction> OwnedBuilders =>
        _ownedBuilders ??= TrackedBuilderSites.Find(_method);

    private IReadOnlyDictionary<CilInstruction, MethodDefinition> ObjectOverrides =>
        _objectOverrides ??= ObjectOverrideSites.Find(_method);

    // Prefixes are bound over the whole body because a call among the arguments is lowered first.
    private IReadOnlyDictionary<CilInstruction, ITypeDefOrRef> ConstrainedCalls =>
        _constrainedCalls ??= ConstrainedCallsOf(_method);

    private static LiftCore NewCore(
        EGraph.EGraph graph, CompileContext context, bool disableChecks, CallConvention? convention)
    {
        var core = new LiftCore(graph, context.Seed, context.TypeShapes, context.Externals,
            context.Constants, disableChecks, convention, context.Statics, context.Boundary,
            context.Geometry, context.Engine.Accepts, context.ObjectShapes);

        core.WidensResidue = context.Hardening is not null;
        core.Reads = context.Reads;
        core.Module = context.Method?.DeclaringModule;
        core.ArgumentCount = context.Method is { } owner
            ? owner.Parameters.Count + (owner.IsStatic ? 0 : 1)
            : 0;

        if (context.DigitRoutine is { } routine)
            core.DigitRoutineIndex = context.InternalCallee?.Invoke(routine);
        if (context.SignedDigitRoutine is { } signed)
            core.SignedDigitRoutineIndex = context.InternalCallee?.Invoke(signed);

        if (context.LiteralWriter is { } laying)
            core.LiteralWriteIndex = context.InternalCallee?.Invoke(laying);

        Dictionary<string, (int Outward, int Inward)> hostCalls = new(StringComparer.Ordinal);
        foreach (var (element, (outward, inward)) in context.ArrayMarshals)
            if (context.InternalCallee?.Invoke(outward) is int outwardIndex
                && context.InternalCallee.Invoke(inward) is int inwardIndex)
                hostCalls[element] = (outwardIndex, inwardIndex);
        core.ArrayMarshals = hostCalls;

        Dictionary<string, (int FromHost, int ToHost)> routines = new(StringComparer.Ordinal);
        foreach (var (element, (fromHost, toHost)) in context.HostRunRoutines)
            if (context.InternalCallee?.Invoke(fromHost) is int fromHostIndex
                && context.InternalCallee.Invoke(toHost) is int toHostIndex)
                routines[element] = (fromHostIndex, toHostIndex);
        core.HostRunRoutines = routines;
        core.CopiedArrays = context.CopiedArrays;
        core.AllocatedArrays = context.AllocatedArrays;
        core.Elements = context.Elements;

        return core;
    }

    private EClassId LowerNewObj(CilInstruction ins, EClassId[] args)
    {
        if (OwnedBuilders.Contains(ins)) return _core.EmitOwnedBuilder();

        var made = _metadata.LowerNewObj(ins, args, _objectShapes, _concreteType, StructShapeOfType,
            _specializedTypes, (ctor, allocated, ctorArgs) => RunConstructor(ins, ctor, allocated, ctorArgs),
            _methodAddressOf);

        WriteRaiseMask(ins, made);
        BindFaultHolder(ins, made);

        return made;
    }

    private void BindFaultHolder(CilInstruction ins, EClassId made)
    {
        var held = _core.Accepts.HolderTypes;
        if (held.Binds is not { } binds) return;
        if ((ins.Operand as IMethodDescriptor)?.DeclaringType is not TypeDefinition declared) return;
        if (!held.ContainsClass(declared) || !HostObjectTypes.IsFault(declared)) return;

        // The framework's cells sit at the offsets of the class that derives the framework's exception.
        var root = declared;
        while (root.BaseType is TypeDefinition above) root = above;
        if (!_objectShapes.TryGetValue(root, out var shape)) return;

        var message = _core.EmitLoadInd(made, shape.Layout.FieldOffset(FrameworkBaseState.MessageCell));
        var inner = _core.EmitLoadInd(made, shape.Layout.FieldOffset(FrameworkBaseState.InnerCell));
        EClassId[] passed = [_core.EmitConst(Value.I64(held.OrdinalOf(declared))), made, message, inner];

        _core.EmitExternalCall(ResolveExternalCall(binds, ins), passed);
    }

    private void WriteRaiseMask(CilInstruction ins, EClassId made)
    {
        if (_exceptionTypes is null) return;
        if ((ins.Operand as IMethodDescriptor)?.DeclaringType is not { } thrown) return;
        if (!ExceptionTypeTable.DerivesFromException(thrown)) return;

        // Only objects this program lays out. A framework exception is a host handle and a write through it goes
        // nowhere.
        if (thrown is not TypeDefinition declared) return;
        if (!_objectShapes.TryGetValue(declared, out var shape)) return;
        if (!shape.Layout.IsPolymorphic) return;

        if (!_exceptionTypes.TryRaiseMaskFor(thrown, out var mask)) return;

        _core.EmitStoreInd(made, _core.EmitConst(Value.I64(mask)), _core.Geometry.RaiseMaskPlace);
    }

    private TypeShape? ConstructedShapeOf(EClassId receiver)
    {
        if (_method?.DeclaringType is { } declaring
            && _objectShapes.TryGetValue(declaring, out var declared))
            return declared;

        return _concreteType.TryGetValue(receiver, out var typeId)
               && _objectShapes.Values.FirstOrDefault(shape => shape.TypeId == typeId) is { } allocated
            ? allocated
            : null;
    }

    private EClassId RunConstructor(
        CilInstruction ins, IMethodDescriptor ctor, EClassId allocated, EClassId[] args)
    {
        if (_internalCallee?.Invoke(ctor) is not int ctorIndex)
            throw Unsupported(ins,
                $"A newobj of '{ctor.DeclaringType?.FullName}' has to run a constructor this program "
                + "carries no slot for.");

        EClassId[] ctorArgs = [allocated, .. args];
        if (!HasStructTypedParameter(ctor) && TryInlineLeaf(ins, ctor, ctorArgs) is not null) return allocated;

        _core.EmitCall(ctorIndex, ctorArgs);
        return allocated;
    }

    private EClassId LowerCallVirt(CilInstruction ins, EClassId[] args, Width[] argWidths)
    {
        if (ConstrainedTypeOf(ins) is { } constrained)
            return LowerConstrainedCallVirt(ins, constrained, args, argWidths);

        if (ins.Operand is not IMethodDescriptor member)
            throw Unsupported(ins, "A callvirt with no method operand is not supported.");

        if (DelegateLowering.TryLower(member, args, _core, _conventions, ins, _concreteType, _notDelegates)
            is { } delegateMember)
            return delegateMember;

        // An Object virtual on a receiver declared as a program class calls its override where the table holds the
        // slot. Anywhere else the call is the host's.
        var callee = ObjectOverrides.TryGetValue(ins, out var over) && _conventions?.VirtualCallFor(over) is not null
            ? over
            : member;

        var receiver = ProvenReceiver(args);

        // A call resolved by the receiver's type enters the callee with a null receiver where the callvirt faults.
        if (receiver is { } typed && _mayBeNull.Contains(args[0]) && !IsPlainCall(callee))
        {
            var kind = _core.ReferenceKinds.Of(args[0]);
            args[0] = _core.NullChecked(args[0]);
            _concreteType[args[0]] = typed;
            _core.ReferenceKinds.Record(args[0], kind);
        }

        var result = _metadata.LowerCallVirt(ins, callee, args, argWidths, _conventions, _concreteType, LowerCall,
            _interfaceImplementationOf);

        if (_resultTypeOf?.Invoke(callee, dispatches: true, receiver) is { } typeId) RecordProvenType(result, typeId);

        return result;
    }

    // A result of a type this compile lays out is always an engine object.
    private void RecordProvenType(EClassId result, int typeId)
    {
        _concreteType[result] = typeId;
        if (_core.ReferenceKinds.Of(result) == ReferenceKind.Unknown)
            _core.ReferenceKinds.Record(result, ReferenceKind.Pointer);
    }

    private int? ProvenReceiver(EClassId[] args)
    {
        return args.Length > 0 && _concreteType.TryGetValue(args[0], out var typeId) ? typeId : null;
    }

    private EClassId LowerLdftn(CilInstruction ins)
    {
        if (ins.Operand is not IMethodDescriptor rawCallee)
            throw Unsupported(ins, "An ldftn with no method operand is not supported.");

        return _metadata.LowerLdftn(ins, ResolveCallee(rawCallee), _internalCallee, _conventions, _methodAddressOf);
    }

    private EClassId LowerLdvirtftn(CilInstruction ins, EClassId[] args)
    {
        if (ins.Operand is not IMethodDescriptor rawCallee)
            throw Unsupported(ins, "An ldvirtftn with no method operand is not supported.");
        if (args.Length != 1)
            throw Unsupported(ins, "An ldvirtftn with no receiver is not supported.");

        return _metadata.LowerLdvirtftn(ins, ResolveCallee(rawCallee), args[0], _conventions);
    }

    private EClassId LowerCalli(CilInstruction ins, EClassId[] args, Width[] argWidths)
    {
        return _metadata.LowerCalli(ins, args, argWidths, _conventions);
    }

    private (EClassId Id, Width Width)? LowerJmp(CilInstruction ins)
    {
        if (ins.Operand is not IMethodDescriptor rawCallee)
            throw Unsupported(ins, "A jmp with no method operand is not supported.");

        var callee = ResolveCallee(rawCallee);
        if (_internalCallee?.Invoke(callee) is not int calleeIndex)
            throw Unsupported(ins,
                $"jmp to {callee.FullName} is not supported because it is not a method of the whole-program blob. This "
                + "frame can only be passed to a method the blob contains.");
        if (callee.Signature is not { } signature)
            throw Unsupported(ins, "A jmp whose target signature cannot be read is not supported.");
        if (HasStructTypedParameter(callee) || StructFieldAccess.StructTypeOf(signature.ReturnType) is not null)
            throw Unsupported(ins,
                $"jmp to {callee.FullName} passes or returns a struct. Its slot count comes from the type but a "
                + "transfer marshals by position.");

        var argCount = signature.ParameterTypes.Count + (signature.HasThis ? 1 : 0);
        if (_method?.Signature is not { } own
            || own.ParameterTypes.Count + (own.HasThis ? 1 : 0) != argCount)
            throw Unsupported(ins,
                $"jmp to {callee.FullName} from a method of a different arity is not a transfer this "
                + "frame protocol can make.");

        _tailTransfer = new TailTransfer(calleeIndex, TransferredArguments(ins, argCount));
        return null;
    }

    private IReadOnlyList<EClassId> TransferredArguments(CilInstruction ins, int argCount)
    {
        var entryValues = new Dictionary<int, SsaValue>();
        foreach (var value in _ssa.Definitions)
        {
            if (!value.Variable.IsParameter) continue;
            if (!value.IsEntry)
                throw Unsupported(ins,
                    $"A jmp in a method that writes argument {value.Variable.Index} would transfer the written value "
                    + "but this driver reads each argument's incoming one.");

            entryValues[GetFlatSlot(value.Variable.Index)] = value;
        }

        var arguments = new EClassId[argCount];
        for (var slot = 0; slot < argCount; slot++)
        {
            if (!entryValues.TryGetValue(slot, out var value))
                throw Unsupported(ins,
                    $"A jmp transfers argument slot {slot} that this method takes the address of. The SSA layer never "
                    + "versioned it and the transfer has no value to read.");
            arguments[slot] = Resolve(value);
        }

        return arguments;
    }

    private (EClassId Id, Width Width)? LowerConstrainedPrefix(CilInstruction ins)
    {
        if (ins.Operand is not ITypeDefOrRef)
            throw Unsupported(ins, "A constrained. prefix with no type operand is not supported.");
        if (_method?.CilMethodBody is null)
            throw Unsupported(ins, "A constrained. prefix outside a method's body has no call to bind it to.");

        return null;
    }

    private ITypeDefOrRef? ConstrainedTypeOf(CilInstruction call)
    {
        return ConstrainedCalls.GetValueOrDefault(call);
    }

    private static IReadOnlyDictionary<CilInstruction, ITypeDefOrRef> ConstrainedCallsOf(MethodDefinition? method)
    {
        Dictionary<CilInstruction, ITypeDefOrRef> calls = new(ReferenceEqualityComparer.Instance);
        if (method?.CilMethodBody is not { } body) return calls;

        var code = body.Instructions;
        for (var at = 0; at + 1 < code.Count; at++)
            if (code[at] is { OpCode.Code: CilCode.Constrained, Operand: ITypeDefOrRef constrained })
                calls[code[at + 1]] = constrained;

        return calls;
    }

    private EClassId LowerConstrainedCallVirt(CilInstruction ins, ITypeDefOrRef constrained,
        EClassId[] args, Width[] argWidths)
    {
        if (ins.Operand is not IMethodDescriptor callee)
            throw Unsupported(ins, "A constrained call with no method operand is not supported.");
        if (args.Length == 0)
            throw Unsupported(ins, "A constrained call with no receiver is not supported.");

        if (constrained is TypeDefinition { IsEnum: true } enumType
            && IsObjectOwnMethod(callee)
            && callee.Name == "ToString"
            && callee.Signature is { ParameterTypes.Count: 0 } enumToString)
        {
            if (enumType.CustomAttributes.Any(IsFlagsAttribute))
                throw Unsupported(ins,
                    $"ToString on the [Flags] enum '{enumType.FullName}' is not lowered because its text names every "
                    + "member the value combines.");

            if (TryLowerEnumToString(ins, enumType, enumToString, args[0]) is { } enumText)
                return enumText;
        }

        if (constrained is TypeDefinition { IsValueType: true } valueType)
        {
            if (!ReferenceEquals(callee.DeclaringType, valueType))
                throw Unsupported(ins,
                    $"A constrained. call of {callee.FullName} is not lowered because value type "
                    + $"'{valueType.FullName}' does not declare it. The call boxes the value and dispatches on the "
                    + "box.");

            return LowerCall(ins, args, argWidths);
        }

        if (constrained is TypeDefinition { IsValueType: false })
        {
            args[0] = _core.EmitLoadInd(args[0], 0);
            return IsPlainCall(callee)
                ? LowerCall(ins, args, argWidths)
                : _metadata.LowerCallVirt(ins, callee, args, argWidths, _conventions, _concreteType, LowerCall,
                    _interfaceImplementationOf);
        }

        // A host method cannot read this VM's box and gets a single cell scalar itself.
        if (constrained is TypeReference frameworkType
            && CorLibScalars.Of(frameworkType) is not null
            && IsObjectOwnMethod(callee)
            && callee.Signature is { } signature)
        {
            args[0] = _core.EmitLoadInd(args[0], 0);
            var bound = new MemberReference(frameworkType, callee.Name, signature);
            return _core.EmitExternalCall(ResolveExternalCall(bound, ins), args);
        }

        // A constrained call to a value type's own implementation makes no box.
        if (constrained is TypeReference implementer
            && CorLibScalars.Of(implementer) is not null
            && OwnImplementation(implementer, callee) is { } implemented)
        {
            args[0] = _core.EmitLoadInd(args[0], 0);
            var bound = new MemberReference(implementer, callee.Name, implemented.Signature);
            return _core.EmitExternalCall(ResolveExternalCall(bound, ins), args);
        }

        // A framework enum declares none of Object's methods either. The host has to box its number.
        if (constrained is TypeReference frameworkEnum
            && IsObjectOwnMethod(callee)
            && frameworkEnum.IsEnum()
            && MetadataFacts.TryHostTypeIndex(frameworkEnum, _core.Externals, out var enumIndex, out _))
        {
            args[0] = _core.EmitFrameworkBox(enumIndex, _core.EmitLoadInd(args[0], 0));
            return _core.EmitExternalCall(ResolveExternalCall(callee, ins), args);
        }

        // A framework value kept in a host box is boxed for Object's methods as the CLR does.
        var hostValue = constrained.ToTypeSignature(true);
        if (IsObjectOwnMethod(callee) && HostValueLocals.IsHostSlotType(hostValue))
        {
            args[0] = BoxHostValue(ins, hostValue, _core.EmitLoadInd(args[0], 0));
            return _core.EmitExternalCall(ResolveExternalCall(callee, ins), args);
        }

        // A generic body over a framework class calls through the address of a host object. The reference is read from
        // it and the call goes to that object's own member.
        if (constrained is TypeReference hostClass
            && IsObjectOwnMethod(callee)
            && callee.Signature is { } heldSignature
            && hostClass.IsClass()
            && MetadataFacts.IsHostObjectSlot(hostClass.ToTypeSignature(false)))
        {
            args[0] = _core.EmitLoadInd(args[0], 0);
            _core.ReferenceKinds.Record(args[0], ReferenceKind.Handle);
            var bound = new MemberReference(hostClass, callee.Name, heldSignature);
            return _core.EmitExternalCall(ResolveExternalCall(bound, ins), args);
        }

        // ECMA reads any other reference type from the address and calls it plainly.
        if ((constrained is TypeSpecification { Signature: { IsValueType: false } referenced }
             && referenced is not GenericParameterSignature)
            || (constrained is TypeReference referenceType && referenceType.IsClass()))
        {
            args[0] = _core.EmitLoadInd(args[0], 0);

            // A class only the framework declares has only host objects and the reference is therefore a handle.
            if (constrained is TypeReference frameworkClass && frameworkClass.IsClass())
                _core.ReferenceKinds.Record(args[0], ReferenceKind.Handle);
            return IsPlainCall(callee)
                ? LowerCall(ins, args, argWidths)
                : _metadata.LowerCallVirt(ins, callee, args, argWidths, _conventions, _concreteType, LowerCall,
                    _interfaceImplementationOf);
        }

        throw Unsupported(ins,
            $"A constrained. call of {callee.FullName} on '{constrained.FullName}' is not lowered because that is not "
            + "a type definition this compile can read.");
    }

    // The public instance member of a framework type that implements an interface member under the same name.
    private static MethodDefinition? OwnImplementation(TypeReference implementer, IMethodDescriptor callee)
    {
        if ((callee.DeclaringType as ITypeDefOrRef)?.ResolveDefinition() is not { IsInterface: true }
            || callee.Signature is not { HasThis: true } declared
            || implementer.ResolveDefinition() is not { } type)
            return null;

        var context = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(callee);
        var wanted = declared.InstantiateGenericTypes(context);

        return type.Methods.FirstOrDefault(method =>
            method is { IsPublic: true, IsStatic: false }
            && method.Name == callee.Name
            && method.Signature is { } own
            && SignatureComparer.Default.Equals(own.ReturnType, wanted.ReturnType)
            && own.ParameterTypes.SequenceEqual(wanted.ParameterTypes, SignatureComparer.Default));
    }

    private EClassId? TryLowerEnumToString(
        CilInstruction ins, TypeDefinition enumType, MethodSignature signature, EClassId receiver)
    {
        if (enumType.Fields.FirstOrDefault(field => !field.IsStatic)?.Signature?.FieldType
                is not { } underlying
            || CorLibScalars.Of(underlying) is null)
            return null;

        List<(long Value, string Name)> members = [];
        foreach (var field in enumType.Fields)
        {
            if (!field.IsStatic || field.Name is not { } name) continue;
            if (EnumMemberValue(field) is not { } value) return null;
            members.Add((value, name.ToString()));
        }

        if (members.Count == 0) return null;

        var value2 = _core.EmitLoadInd(receiver, 0);
        _core.NoteScalarReceiver(value2, underlying.FullName);
        var bound = new MemberReference(underlying.ToTypeDefOrRef(), ins.Operand is IMethodDescriptor m
            ? m.Name
            : "ToString", signature);
        var text = _core.EmitExternalCall(ResolveExternalCall(bound, ins), [value2]);
        _metadata.NoteDecimalText(bound, [value2], text);

        foreach (var (memberValue, memberName) in members)
        {
            var matches = _core.EmitCompare(CmpKind.Equal, false, value2,
                _core.EmitConst(Value.I64(memberValue)));
            text = _core.EmitSelect(matches, _core.EmitLoadString(memberName), text);
        }

        return text;
    }

    private static long? EnumMemberValue(FieldDefinition field)
    {
        if (field.Constant?.Value?.Data is not { } data) return null;

        return field.Constant.Type switch
        {
            ElementType.I1 when data.Length >= 1 => (sbyte)data[0],
            ElementType.U1 or ElementType.Boolean when data.Length >= 1 => data[0],
            ElementType.I2 when data.Length >= 2 => BitConverter.ToInt16(data, 0),
            ElementType.U2 or ElementType.Char when data.Length >= 2 => BitConverter.ToUInt16(data, 0),
            ElementType.I4 when data.Length >= 4 => BitConverter.ToInt32(data, 0),
            ElementType.U4 when data.Length >= 4 => BitConverter.ToUInt32(data, 0),
            ElementType.I8 when data.Length >= 8 => BitConverter.ToInt64(data, 0),
            ElementType.U8 when data.Length >= 8 => unchecked((long)BitConverter.ToUInt64(data, 0)),
            _ => null
        };
    }

    private static bool IsFlagsAttribute(CustomAttribute attribute)
    {
        return attribute.Constructor?.DeclaringType?.IsTypeOf("System", "FlagsAttribute") == true;
    }

    private static bool IsObjectOwnMethod(IMethodDescriptor callee)
    {
        return callee.DeclaringType is { } owner
               && (owner.IsTypeOf("System", "Object") || owner.IsTypeOf("System", "ValueType"));
    }

    private bool IsPlainCall(IMethodDescriptor callee)
    {
        return MetadataFacts.IsPlainCall(callee, _conventions);
    }

    private EClassId LowerCall(CilInstruction ins, EClassId[] args, Width[] argWidths)
    {
        var result = LowerCallCore(ins, args, argWidths);

        if (ins.Operand is IMethodDescriptor callee
            && _resultTypeOf?.Invoke(callee, ins.OpCode.Code == CilCode.Callvirt, ProvenReceiver(args)) is { } typeId)
            RecordProvenType(result, typeId);

        return result;
    }

    // The program marks its derivation by calling a method of its own. The call follows as any other.
    private void DeriveSecret(CilInstruction ins, MethodDefinition unlock, EClassId[] args)
    {
        if (args.Length != 1)
            throw Unsupported(ins, "The method a build names as its derivation takes the candidate and nothing else.");

        if (unlock.Signature?.ParameterTypes[0].IsTypeOf("System", "String") == true)
        {
            _core.EmitSecretUnlockText(args[0]);

            return;
        }

        // A character array the host made is copied into this machine's memory first.
        var candidate = FindHostRunRoutines(ins, unlock, 0, args[0]) is { } routines
            ? _core.EmitCall(routines.FromHost, [args[0], EmitIsHostRun(args[0])])
            : args[0];
        _core.EmitSecretUnlock(candidate);
    }

    private EClassId LowerCallCore(CilInstruction ins, EClassId[] args, Width[] argWidths)
    {
        if (ins.Operand is not IMethodDescriptor rawCallee)
            throw Unsupported(ins, "A call with no method operand is not supported.");

        if (_secretUnlock is not null && ReferenceEquals(ResolveCallee(rawCallee), _secretUnlock))
            DeriveSecret(ins, _secretUnlock, args);

        if (_metadata.TryLowerTypeInitializerGuard(ins, args, out var guarded))
            return guarded;

        if (_metadata.TryLowerRunValue(ins, out var drawn))
            return drawn;

        // A MethodSpecification must become its specialized clone first because every check below needs the substituted
        // signature.
        var callee = ResolveCallee(rawCallee);

        if (callee.Name == ".ctor"
            && args.Length >= 1
            && _method is { IsConstructor: true }
            && OwnDefinitions.FindMethod(callee) is { IsConstructor: true } declaredBase
            && GenericSharing.IsTrivialConstructor(declaredBase))
            return _core.EmitConst(Value.I64(0));

        if (callee.Name == ".ctor"
            && args.Length >= 1
            && _method is { IsConstructor: true }
            && callee.DeclaringType is not TypeDefinition)
        {
            if (args.Length == 1 && FrameworkBaseState.IsStateless(callee))
                return _core.EmitConst(Value.I64(0));

            if (FrameworkBaseState.TryBaseConstructorCells(callee, out var baseCells)
                && baseCells.Count == args.Length - 1
                && ConstructedShapeOf(args[0]) is { } constructedShape)
            {
                for (var cell = 0; cell < baseCells.Count; cell++)
                    _core.EmitStoreInd(args[0], args[cell + 1],
                        constructedShape.Layout.FieldOffset(baseCells[cell]));

                return _core.EmitConst(Value.I64(0));
            }

            throw Unsupported(ins,
                $"A constructor chaining to '{callee.DeclaringType?.FullName}' passes its state to a type this "
                + "compiler does not dissolve and there is no cell to store it in.");
        }

        // This must run before the arguments are narrowed. A narrowed character or boolean is no longer the constant
        // that owned builders are decided from.
        if (BuilderLowering.TryLowerBuilderMember(callee, args, _core) is { } owned) return owned;
        if (DelegateLowering.TryLower(callee, args, _core, _conventions, ins) is { } delegateMember) return delegateMember;

        // Narrow the arguments before either call shape. An inlined body reads these classes directly.
        TruncateCallArgs(callee, args, argWidths, ins);

        // A value proved to be the other kind never reaches this call and is replaced by null.
        if ((HostObjectMark.IsHeld(callee) || HostObjectMark.IsOwned(callee)) && args.Length == 1)
        {
            var kind = HostObjectMark.IsHeld(callee) ? ReferenceKind.Handle : ReferenceKind.Pointer;
            var proved = _core.ReferenceKinds.Of(args[0]);
            var marked = proved != ReferenceKind.Unknown && proved != kind
                ? _core.EmitConst(Value.Ref(_core.Boundary.NullHandle))
                : args[0];
            _core.ReferenceKinds.Record(marked, kind);

            return marked;
        }

        if (_internalCallee?.Invoke(callee) is int calleeIndex)
        {
            // A copy routine takes the run as it is because it tells host runs from engine runs itself.
            if (ResolveCallee(callee) is MethodDefinition routine && ArrayMarshalSynthesis.IsCopyRoutine(routine))
                return RecordKindOfReturn(callee, _core.EmitCall(calleeIndex, HeldWhereProved(routine, args)));

            // TryInlineLeaf's arity check rejects structs with several fields. This guard covers those with one.
            if (HasStructTypedParameter(callee)) return CallWithHostRuns(ins, callee, calleeIndex, args);

            if (TryInlineLeaf(ins, callee, args) is { } inlined)
                return RecordKindOfReturn(callee, inlined);

            return CallWithHostRuns(ins, callee, calleeIndex, args);
        }

        // Match these before the binder. It checks whether references are the host's and an address is a number.
        if (_core.Accepts.AtomicAsLoadStore && AtomicIntrinsic.OperationOf(callee) is { } atomic)
            return LoweredAtomic(atomic, args);
        if (MemoryIntrinsic.IsPeek(callee) && args.Length == 1)
            return _core.EmitPeek(args[0]);
        if (MemoryIntrinsic.IsPoke(callee) && args.Length == 2)
            return _core.EmitPoke(args[0], args[1]);
        if (Reinterpretation.IsReferenceAs(callee) && args.Length == 1) return args[0];
        if (SharedEmptyRun.MadeByEngine(callee) is { } empty
            && args.Length == 0
            && ArrayElementCells(empty.ToTypeDefOrRef()) is > 0 and var cells)
            return _core.EmitNewArr(
                _core.EmitConst(Value.I64(0)), cells, LiftCore.ArrayLayoutOf(empty.ToTypeDefOrRef(), cells),
                _core.IsPacked(empty.ToTypeDefOrRef()));

        if (_metadata.TryLowerTextMember(callee, args) is { } text) return text;

        if (TryLowerFaultMember(ins, callee, args) is { } fault) return fault;

        RefuseEngineDelegate(callee, args, ins);
        RefuseEngineArrays(callee, args, ins);

        var external = ResolveExternalCall(callee, ins,
            Held(_core.HostOperandsOf(callee, args, _concreteType), callee, ins));
        MarshalHostArrays(external, args);

        var crossed = _core.EmitExternalCall(external, args);
        _metadata.NoteDecimalText(callee, args, crossed);

        return crossed;
    }

    // Only classes found reaching the host have a holder.
    private HostHolderOperands Held(HostHolderOperands holders, IMethodDescriptor callee, CilInstruction ins)
    {
        foreach (var (position, typeId) in holders.ByPosition)
            if (_objectShapes.FirstOrDefault(shaped => shaped.Value.TypeId == typeId).Key is { } type
                && !_core.Accepts.HolderTypes.ContainsClass(type))
                throw Unsupported(ins,
                    $"{callee.DeclaringType?.FullName}::{callee.Name} is passed an object of '{type.FullName}' in "
                    + $"position {position}. The host is given no holder for that class and nothing would stand for "
                    + "it.");

        return holders;
    }

    private void RefuseEngineDelegate(IMethodDescriptor callee, EClassId[] args, CilInstruction ins)
    {
        if (_conventions is not { DelegatesAsObjects.Count: > 0 }) return;
        if (callee.Signature is not { } signature || IsHoldersMember(callee)) return;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(callee);
        var first = 0;
        if (signature.HasThis && callee.Name?.ToString() != ".ctor")
        {
            first = 1;
            if (args.Length > 0 && callee.DeclaringType?.FullName is { } owner)
                RefuseUnprovenWord(callee, owner, "the receiver", args[0], ins);
        }

        for (var i = 0; i < signature.ParameterTypes.Count && first + i < args.Length; i++)
            if (signature.ParameterTypes[i].InstantiateGenericTypes(generics).FullName is { } declared)
                RefuseUnprovenWord(callee, declared, $"the argument in position {i}", args[first + i], ins);
    }

    // The host cannot read an array this machine made. Where an object is declared no routine copies it across.
    private void RefuseEngineArrays(IMethodDescriptor callee, EClassId[] args, CilInstruction ins)
    {
        if (callee.Signature is not { } signature || IsHoldersMember(callee)) return;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(callee);
        var first = signature.HasThis && callee.Name?.ToString() != ".ctor" ? 1 : 0;
        for (var i = 0; i < signature.ParameterTypes.Count && first + i < args.Length; i++)
        {
            var value = args[first + i];
            var declared = signature.ParameterTypes[i].InstantiateGenericTypes(generics);
            if (IsEngineArray(value) && DelegatesAsObjects.IsObjectLike(declared.FullName))
                throw Unsupported(ins,
                    $"{callee.DeclaringType?.FullName}::{callee.Name} is passed an array in position {i} that this "
                    + "program made as an object. The host cannot read it.");

            // Where no routine copies the element type the host would read an engine array as nothing.
            if (ArrayMarshalSynthesis.IsPassedArray(declared) && !_core.CopiesToHost(declared)
                                                              && MayBeEngineArray(value, declared))
                throw Unsupported(ins,
                    $"{callee.DeclaringType?.FullName}::{callee.Name} is passed a value in position {i} as a "
                    + $"{declared.FullName} that may be an array this program made. No routine copies an array of its "
                    + "element to the host and the host would read nothing.");
        }
    }

    // A value proven to be a program object is not an array.
    private bool MayBeEngineArray(EClassId value, TypeSignature declared)
    {
        return IsEngineArray(value)
               || (_core.ReferenceKinds.Of(value) != ReferenceKind.Handle
                   && !_concreteType.ContainsKey(value)
                   && ArrayMarshalSynthesis.PassedArrayElement(declared) is { } element
                   && _core.AllocatedArrays.MayHold(element));
    }

    // The holder type's members belong to the engine and take values unchanged.
    private bool IsHoldersMember(IMethodDescriptor callee)
    {
        return _core.Accepts.HolderTypes.GetOrdinal?.DeclaringType is { } holders
               && SignatureComparer.Default.Equals(callee.DeclaringType, holders);
    }

    private void RefuseUnprovenWord(
        IMethodDescriptor callee, string declared, string where, EClassId word, CilInstruction ins)
    {
        if (!DelegatesAsObjects.IsObjectLike(declared)) return;
        if (_core.ReferenceKinds.Of(word) == ReferenceKind.Handle || _concreteType.ContainsKey(word)) return;
        if (_notDelegates.Contains(word) || DelegateLowering.IsNull(_core, word)) return;

        throw Unsupported(ins,
            $"{callee.DeclaringType?.FullName}::{callee.Name} is passed {where} as {declared} and the program stores "
            + "delegates into objects. This compile cannot prove the value is not one and the host cannot read a "
            + "delegate this program made.");
    }

    private EClassId LoweredAtomic(string operation, EClassId[] args)
    {
        if (operation == "Barrier") return _core.Effect;

        var address = args[0];
        if (operation == "Read") return _core.EmitPeek(address);
        if (!_core.Accepts.EntriesRunAtOnce)
            return operation == "Write" ? _core.EmitPoke(address, args[1]) : LowerInterlocked(operation, args);

        var none = _core.EmitConst(Value.I64(0));
        _core.EmitTypeInitializerOnce(TypeInitializerOp.Take, none);
        var result = operation == "Write" ? _core.EmitPoke(address, args[1]) : LowerInterlocked(operation, args);
        _core.EmitTypeInitializerOnce(TypeInitializerOp.Give, none);

        return result;
    }

    private EClassId LowerInterlocked(string operation, EClassId[] args)
    {
        var address = args[0];
        var held = _core.EmitPeek(address);
        switch (operation)
        {
            case "Exchange":
                _core.EmitPoke(address, args[1]);
                return held;
            case "CompareExchange":
                var matches = _core.EmitCompare(
                    CmpKind.Equal, false, _core.Decode(held), _core.Decode(args[2]));
                _core.EmitPoke(address, _core.EmitSelect(matches, args[1], held));
                return held;
        }

        var by = operation switch
        {
            "Add" => args[1],
            "Increment" => _core.EmitConst(Value.I64(1)),
            _ => _core.EmitConst(Value.I64(-1))
        };
        var sum = _core.EmitBinary(ENodeOp.Add, held, by);
        _core.EmitPoke(address, sum);

        return sum;
    }

    private EClassId CallWithHostRuns(CilInstruction ins, IMethodDescriptor callee, int calleeIndex, EClassId[] args)
    {
        List<(int ToHost, EClassId Copy, EClassId Host, EClassId IsHost)> copies = [];
        var passed = args;
        if (callee.Signature is { } signature)
        {
            var first = signature.HasThis ? 1 : 0;
            for (var i = 0; i < signature.ParameterTypes.Count; i++)
            {
                var operand = first + i;
                if (operand >= args.Length) break;
                if (signature.ParameterTypes[i] is not SzArrayTypeSignature) continue;
                if (FindHostRunRoutines(ins, callee, i, args[operand]) is not { } routines) continue;

                var held = EmitIsHostRun(args[operand]);
                var copy = _core.EmitCall(routines.FromHost, [args[operand], held]);
                if (ReferenceEquals(passed, args)) passed = [.. args];
                passed[operand] = copy;
                copies.Add((routines.ToHost, copy, args[operand], held));
            }
        }

        var result = RecordKindOfReturn(callee, _core.EmitCall(calleeIndex, passed));
        foreach (var (toHost, copy, host, held) in copies) _core.EmitCall(toHost, [copy, host, held]);

        return result;
    }

    // A run of unknown origin may be the host's. It is told apart at the call when a routine copies its element type.
    private (int FromHost, int ToHost)? FindHostRunRoutines(CilInstruction ins, IMethodDescriptor callee, int position, EClassId run)
    {
        var kind = _core.ReferenceKinds.Of(run);
        if (kind == ReferenceKind.Pointer || _core.IsNull(run)) return null;

        if (MetadataFacts.IsHostObjectSlot(callee.Signature?.ParameterTypes[position])) return null;

        if (callee.Signature?.ParameterTypes[position] is { } declared
            && ArrayMarshalSynthesis.ElementOf(declared) is { } element
            && _core.HostRunRoutines.TryGetValue(element, out var routines))
            return routines;

        if (kind == ReferenceKind.Unknown) return null;

        throw Unsupported(ins,
            $"{callee.FullName} is passed a run the host made in position {position} and no routine writes a run of "
            + "that element type into this machine's memory.");
    }

    // A run proved to be the host's stays the host's whatever the calling site assumed.
    private EClassId[] HeldWhereProved(MethodDefinition routine, EClassId[] args)
    {
        var run = ArrayMarshalSynthesis.HeldRunOf(routine);
        if (args.Length < 2 || run >= args.Length - 1
                            || _core.ReferenceKinds.Of(args[run]) != ReferenceKind.Handle)
            return args;

        EClassId[] passed = [.. args];
        passed[^1] = _core.EmitConst(Value.I64(1));

        return passed;
    }

    private EClassId EmitIsHostRun(EClassId run)
    {
        return _core.ReferenceKinds.Of(run) == ReferenceKind.Handle
            ? _core.EmitConst(Value.I64(1))
            : _core.EmitIsHostObject(run);
    }

    private EClassId RecordKindOfReturn(IMethodDescriptor callee, EClassId returned)
    {
        if (MetadataFacts.ReturnsOnlyHostObjects(callee))
            _core.ReferenceKinds.Record(returned, ReferenceKind.Handle);

        return returned;
    }

    private string MissingInternalCallee(IMethodDescriptor callee)
    {
        if (_internalCallee is null)
            return $"call to {callee.FullName} cannot be resolved: this lowering was given no "
                   + "whole-program call table to resolve it against.";

        return callee is MethodDefinition
            ? $"call to {callee.FullName} has no whole-program internal-call entry. This module declares the method "
              + "but the compile did not give it a program slot."
            : $"call to {callee.FullName} has no whole-program internal-call entry because the call site names it by "
              + "reference and no slot can match it.";
    }

    private Width CallReturnWidth(CilInstruction ins)
    {
        return ins.Operand is IMethodDescriptor callee
            ? WidthInference.ReturnWidth(ResolveCallee(callee))
            : Width.Int64;
    }

    private EClassId[] EmitStructReturningCall(
        InstructionExpression<CilInstruction> callExpr, IMethodDescriptor callee, StructShape shape)
    {
        var callIns = callExpr.Instruction;

        int? calleeIndex = IsPlainCallSite(callIns)
            ? _internalCallee?.Invoke(callee) ?? throw Unsupported(callIns, MissingInternalCallee(callee))
            : null;
        if (_returnBufferOffsets?.TryGetValue(callIns, out var bufferOffset) is not true)
            throw Unsupported(callIns,
                "This method's struct-returning call site(s) were not sized by the whole-method return-buffer "
                + "pre-pass.");

        // A struct argument is expanded into its leaves. The callee reads the buffer pointer after all of them.
        List<EClassId> flatArgList = [];
        List<Width> flatWidthList = [];
        var parameterTypes = callee.Signature?.ParameterTypes;
        var firstParameter = callExpr.Arguments.Count - (parameterTypes?.Count ?? 0);
        for (var i = 0; i < callExpr.Arguments.Count; i++)
        {
            var declared = i >= firstParameter && parameterTypes is not null
                ? parameterTypes[i - firstParameter]
                : null;

            if (declared is not null && StructFieldAccess.StructTypeOf(declared) is { } argStructType)
            {
                foreach (var leaf in StructLeaves(callExpr.Arguments[i], argStructType, callIns))
                {
                    flatArgList.Add(leaf);
                    flatWidthList.Add(Width.Int64);
                }

                continue;
            }

            var (argId, argWidth) = Eval(callExpr.Arguments[i]);
            flatArgList.Add(_core.Decode(argId));
            flatWidthList.Add(argWidth);
        }

        var bufferPtr = _core.FrameAddrNode(bufferOffset);
        flatArgList.Add(bufferPtr);
        flatWidthList.Add(Width.Int64);

        EClassId[] flatArgs = [.. flatArgList];
        Width[] flatWidths = [.. flatWidthList];

        TruncateCallArgs(callee, flatArgs, flatWidths, callExpr.Instruction);
        if (calleeIndex is { } index)
            _core.EmitCall(index, flatArgs);
        else
            _metadata.LowerBufferedCallVirt(
                callIns, callee, flatArgs, _conventions, _concreteType, _interfaceImplementationOf);

        // The callers index the leaf fields in this flattened order.
        StructFieldAccess.LeafField[] leaves = [.. StructFieldAccess.LeafFields(shape)];
        var fieldValues = new EClassId[leaves.Length];
        for (var i = 0; i < leaves.Length; i++)
            fieldValues[i] = _core.EmitLoadInd(bufferPtr, leaves[i].Offset);
        return fieldValues;
    }

    private static bool HasStructTypedParameter(IMethodDescriptor callee)
    {
        return callee.Signature is { } sig && sig.ParameterTypes.Any(t =>
            StructFieldAccess.StructTypeOf(t) is not null || StructFieldAccess.ByRefStructTypeOf(t) is not null);
    }

    private void TruncateCallArgs(IMethodDescriptor callee, EClassId[] args, Width[] argWidths, CilInstruction ins)
    {
        _metadata.TruncateCallArgs(callee, args, argWidths, ins);
    }
}
