using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>The module classes the host may be given an object of.</summary>
internal sealed class HostObjectTypes
{
    private readonly HashSet<TypeDefinition> _types;
    private readonly IReadOnlyList<ITypeDefOrRef> _contracts;

    // The framework exception types that the module's faults derive from.
    private readonly HashSet<string> _faultBases;

    private HostObjectTypes(
        IReadOnlyList<TypeDefinition> types,
        IReadOnlyList<ITypeDefOrRef> contracts,
        bool calledBack,
        IReadOnlyList<TypeSignature> callbacks,
        MethodDefinition? kind = null,
        MethodDefinition? tell = null,
        MethodDefinition? binds = null,
        IReadOnlyList<MethodDefinition>? calling = null,
        IReadOnlyList<MethodDefinition>? hands = null,
        IReadOnlyDictionary<TypeDefinition, TypeDefinition>? standIns = null,
        bool boxesLeave = false)
    {
        Types = types;
        BoxesLeave = boxesLeave;
        StandIns = standIns ?? new Dictionary<TypeDefinition, TypeDefinition>(ReferenceEqualityComparer.Instance);
        CalledBack = calledBack;
        Callbacks = callbacks;
        Calling = calling ?? [];
        DelegateEntries = hands ?? [];
        _types = new HashSet<TypeDefinition>(types, ReferenceEqualityComparer.Instance);
        _contracts = contracts;
        FindClass = kind;
        GetOrdinal = tell;
        Binds = binds;
        Faults = [.. types.Where(IsFault)];
        _faultBases = new HashSet<string>(
            Faults.SelectMany(fault => ExceptionTypeTable.ChainNamesOf(fault) ?? [])
                .Where(name => !Faults.Any(own => own.FullName == name)),
            StringComparer.Ordinal);
    }

    public static HostObjectTypes None { get; } = new([], [], false, []);

    /// <summary>Gets the classes the host may be given in ordinal order starting from one.</summary>
    public IReadOnlyList<TypeDefinition> Types { get; }

    /// <summary>Gets the classes the host holds boxed program values as and the type of each value.</summary>
    public IReadOnlyDictionary<TypeDefinition, TypeDefinition> StandIns { get; }

    public bool IsEmpty => Types.Count == 0 && Callbacks.Count == 0 && !BoxesLeave;

    /// <summary>Gets whether a box of a program struct may reach the host as a stand-in.</summary>
    public bool BoxesLeave { get; }

    /// <summary>Gets the delegate types the module passes to the framework.</summary>
    public IReadOnlyList<TypeSignature> Callbacks { get; }

    /// <summary>Gets the callback entry of each of <see cref="Callbacks" /> in that order.</summary>
    public IReadOnlyList<MethodDefinition> Calling { get; }

    /// <summary>
    ///     Gets the entries that turn an engine delegate into a host delegate when it is put into an object.
    /// </summary>
    public IReadOnlyList<MethodDefinition> DelegateEntries { get; }

    public bool CalledBack { get; }

    /// <summary>Gets the entry the host calls to get the class of the object at an address.</summary>
    public MethodDefinition? FindClass { get; }

    /// <summary>Gets the member a program calls for the ordinal of a reference it returns.</summary>
    public MethodDefinition? GetOrdinal { get; }

    /// <summary>Gets the host member a program calls to bind a new fault's holder to it.</summary>
    public MethodDefinition? Binds { get; }

    /// <summary>
    ///     Gets the host object classes that derive from the framework's exception in <see cref="Types" /> order.
    /// </summary>
    public IReadOnlyList<TypeDefinition> Faults { get; }

    public HostObjectTypes Adding(
        MethodDefinition? kind,
        MethodDefinition tell,
        MethodDefinition? binds,
        IReadOnlyList<MethodDefinition> calling,
        IReadOnlyList<MethodDefinition> hands)
    {
        return new HostObjectTypes(
            Types, _contracts, CalledBack, Callbacks, kind, tell, binds, calling, hands, StandIns, BoxesLeave);
    }

    /// <summary>Returns this description with stand-ins appended. Existing ordinals do not move.</summary>
    public HostObjectTypes WithStandIns(IReadOnlyDictionary<TypeDefinition, TypeDefinition> standIns)
    {
        if (standIns.Count == 0) return this;

        List<ITypeDefOrRef> contracts = [.. _contracts];
        HashSet<string> gathered = new(
            contracts.Select(contract => contract.FullName ?? string.Empty), StringComparer.Ordinal);
        foreach (var standIn in standIns.Keys) Gather(standIn, contracts, gathered);

        // Stand-ins are added before the build writes the members `Adding` records.
        return new HostObjectTypes(
            [.. Types, .. standIns.Keys], contracts, true, Callbacks, standIns: standIns, boxesLeave: BoxesLeave);
    }

    public bool HasDelegateEntry(string? name)
    {
        return name is not null
               && DelegateEntries.Any(entry => entry.Signature?.ParameterTypes is [{ } passed]
                                    && string.Equals(passed.FullName, name, StringComparison.Ordinal));
    }

    public int? CallbackOf(TypeSignature? declared)
    {
        if (declared is null) return null;

        for (var at = 0; at < Callbacks.Count; at++)
            if (SignatureComparer.Default.Equals(Callbacks[at], declared))
                return at;

        return null;
    }

    public static HostObjectTypes Of(ModuleDefinition module, IReadOnlySet<MethodDefinition> kept)
    {
        // A class only kept methods make gets no holder.
        var made = Made(module, kept);
        var replaced = ReplacedBy(module);
        List<TypeDefinition> candidates = [];
        foreach (var type in module.GetAllTypes())
            if (made.Contains(type) && (CanHaveHolder(type, replaced) || IsFault(type)))
                candidates.Add(type);

        // A library keeps every class. The lowering refuses other ways of passing them.
        var callbacks = PassedDelegates.Of(module);
        var targets = callbacks.Count == 0 ? [] : DelegateTargets(module);
        var reach = new Lazy<ObjectReach>(() => ObjectReach.Of(module));
        var reaching = Reaching(module, reach, candidates, kept, callbacks.Count > 0);
        var readBack = ReadBackTypes(module, kept);
        bool ReachedByCallback(TypeDefinition type)
        {
            return targets.Any(target => TypeHierarchy.Inherits(type, target))
                   || callbacks.Any(passed => Carries(passed, type));
        }

        // A class read back from a host call keeps its holder. A call split by type tests keeps a branch for a value
        // the host holds.
        candidates.RemoveAll(type => IsFrameworkFacing(type) && !IsFault(type) && !ReachedByCallback(type)
                                     && !IsReadBack(type, readBack) && reaching is not null
                                     && !reaching.Contains(type));
        // Locked objects and objects stored in host made object arrays stay as themselves on the host. Their classes
        // keep holders.
        var identified = Identified(module, reach, candidates, kept);
        // An object the framework returns as a program class must be identified inside the host call.
        var exposed = identified.Count > 0
                      || candidates.Any(type => IsFault(type) || IsFrameworkFacing(type) || IsReadBack(type, readBack));
        candidates.RemoveAll(type => !IsFault(type) && !IsFrameworkFacing(type) && !ReachedByCallback(type)
                                     && !identified.Contains(type) && !(exposed && (reaching?.Contains(type) ?? true)));

        // A box of a program struct that may reach the host needs a stand-in even with no candidate classes.
        var boxesLeave = BoxesReachHost(module, reach.Value, kept);
        if (candidates.Count == 0 && callbacks.Count == 0 && !boxesLeave) return None;

        // Declared bases are included to put one slot first in every class.
        HashSet<TypeDefinition> closed = new(ReferenceEqualityComparer.Instance);
        foreach (var type in candidates)
            for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
                closed.Add(level);

        List<TypeDefinition> types = [.. module.GetAllTypes().Where(closed.Contains)];
        List<ITypeDefOrRef> contracts = [];
        HashSet<string> gathered = new(StringComparer.Ordinal);
        foreach (var type in types) Gather(type, contracts, gathered);

        // A called back delegate type's value may be a delegate the engine made.
        contracts.AddRange(callbacks.Select(argument => argument.ToTypeDefOrRef()));

        var calledBack = callbacks.Count > 0 || identified.Count > 0
                         || candidates.Any(type => IsFrameworkFacing(type) || IsReadBack(type, readBack));

        return new HostObjectTypes(types, contracts, calledBack, callbacks, boxesLeave: boxesLeave);
    }

    private static bool BoxesReachHost(ModuleDefinition module, ObjectReach reach, IReadOnlySet<MethodDefinition> kept)
    {
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body || kept.Contains(method)) continue;

            var stack = LiftedBody.Of(body).Stack;
            foreach (var instruction in body.Instructions)
            foreach (var (depth, _) in PassedValues(instruction, stack, kept, null))
                if (reach.ReachOf(body, instruction, depth) is { Boxes: { Any: true } or { Made.Count: > 0 } })
                    return true;
        }

        return false;
    }

    public static bool HasFrameworkCallbacks(ModuleDefinition module)
    {
        var made = Made(module, new HashSet<MethodDefinition>());
        var replaced = ReplacedBy(module);

        return module.GetAllTypes().Any(
            type => made.Contains(type) && (CanHaveHolder(type, replaced) || IsFault(type)) && IsFrameworkFacing(type));
    }

    /// <summary>
    ///     Determines whether the framework may return a module object to the module typed as one of its classes or
    ///     interfaces.
    /// </summary>
    public static bool ReadsOwnBack(ModuleDefinition module)
    {
        var readBack = ReadBackTypes(module, new HashSet<MethodDefinition>());
        if (readBack.Count == 0) return false;

        var made = Made(module, new HashSet<MethodDefinition>());
        var replaced = ReplacedBy(module);

        return module.GetAllTypes().Any(
            type => made.Contains(type) && CanHaveHolder(type, replaced) && IsReadBack(type, readBack));
    }

    public bool ContainsClass(TypeDefinition type)
    {
        return type is not null && _types.Contains(type);
    }

    /// <summary>Returns the one-based ordinal of a host object class.</summary>
    public int OrdinalOf(TypeDefinition type)
    {
        for (var at = 0; at < Types.Count; at++)
            if (ReferenceEquals(Types[at], type))
                return at + 1;

        throw new ArgumentException(
            $"'{type?.FullName}' is not a class this build keeps as a host object.", nameof(type));
    }

    public bool MayBeHostObject(TypeSignature? declared)
    {
        if (declared is null) return false;
        if (declared is ByReferenceTypeSignature reference) declared = reference.BaseType;
        if (declared.IsValueType) return false;
        if (declared.IsTypeOf("System", "Object")) return true;
        if (IsEmpty) return false;
        if (declared is TypeDefOrRefSignature { Type: TypeDefinition defined } && _types.Contains(defined))
            return true;

        // Contracts are compared by name because classes may be renamed. A value of a fault's framework base may be a
        // module object or the host's.
        return declared.FullName is { } name
               && (_faultBases.Contains(name) || _contracts.Any(contract => contract.FullName == name));
    }

    public bool IsHostObject(TypeSignature? declared)
    {
        if (declared is ByReferenceTypeSignature reference) declared = reference.BaseType;
        if (declared is not TypeDefOrRefSignature { Type: TypeDefinition defined }) return false;

        return defined.IsInterface ? OnlyHeldImplement(defined) : _types.Contains(defined);
    }

    // A struct implementer would be a box in engine memory.
    private bool OnlyHeldImplement(TypeDefinition contract)
    {
        var implementers = TypeHierarchy.Implementers(contract);

        return implementers.Count > 0
               && implementers.All(type => !type.IsValueType && (type.IsAbstract || _types.Contains(type)));
    }

    public static bool IsPassedAsHostObject(TypeSignature declared)
    {
        if (declared is SzArrayTypeSignature or ArrayTypeSignature or PointerTypeSignature
            or ByReferenceTypeSignature or FunctionPointerTypeSignature or GenericParameterSignature)
            return false;
        if (declared.ElementType is ElementType.Void or ElementType.Boolean or ElementType.Char
            or ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2
            or ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8
            or ElementType.I or ElementType.U or ElementType.R4 or ElementType.R8)
            return false;
        if (!declared.IsValueType) return true;
        if (declared.ToTypeDefOrRef() is not { } named || named is TypeDefinition) return false;

        named.Resolve((named as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);

        return definition is not { IsEnum: true };
    }

    // Returns null for a library because outside callers require every candidate.
    private static HashSet<TypeDefinition>? Reaching(
        ModuleDefinition module, Lazy<ObjectReach> reach, List<TypeDefinition> candidates,
        IReadOnlySet<MethodDefinition> kept, bool calledBack)
    {
        if (module.ManagedEntryPointMethod is not { } entry) return null;

        var delegated = calledBack ? DelegatedMethods(module) : [];
        List<(MethodDefinition Method, StackProducers Stack)> bodies =
        [
            .. module.GetAllTypes()
                .SelectMany(type => type.Methods)
                .Where(method => method.CilMethodBody is not null && !kept.Contains(method))
                .Select(method => (method, LiftedBody.Of(method.CilMethodBody!).Stack))
        ];

        // Each class found to reach the host adds the members the host may call. The loop repeats until no class is
        // added.
        HashSet<TypeDefinition> reaching = new(ReferenceEqualityComparer.Instance);
        while (true)
        {
            var called = candidates.Where(
                type => IsFault(type) || (IsFrameworkFacing(type) && reaching.Contains(type)));
            var hostCalled = HostCalled(called, entry, delegated);
            var before = reaching.Count;
            foreach (var (method, stack) in bodies)
            {
                var calledByHost = hostCalled.Contains(method);
                foreach (var instruction in stack.Body.Instructions)
                foreach (var (depth, slot) in PassedValues(instruction, stack, kept, calledByHost ? method : null))
                    AddFlowing(reach.Value, stack, instruction, depth, slot, candidates, reaching);
            }

            if (reaching.Count == before) return reaching;
        }
    }

    private static HashSet<TypeDefinition> Identified(
        ModuleDefinition module, Lazy<ObjectReach> reach, List<TypeDefinition> candidates,
        IReadOnlySet<MethodDefinition> kept)
    {
        HashSet<TypeDefinition> identified = new(ReferenceEqualityComparer.Instance);
        var arrays = HostObjectArrays.Holds(module);
        var locks = MonitorLocks.Holds(module);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body || kept.Contains(method)
                                                    || !body.Instructions.Any(instruction =>
                                                        (locks && IsMonitorCall(instruction))
                                                        || (arrays && IsElementStore(instruction))))
                continue;

            var stack = LiftedBody.Of(body).Stack;
            foreach (var instruction in body.Instructions)
            {
                if (locks && IsMonitorCall(instruction)
                    && instruction.Operand is IMethodDescriptor
                    {
                        Signature.ParameterTypes: [var taken, ..] parameters
                    })
                    AddFlowing(reach.Value, stack, instruction, parameters.Count - 1, taken, candidates, identified);
                else if (arrays && IsElementStore(instruction)
                                && ArrayElementOf(instruction, stack) is { ElementType: ElementType.Object } element)
                    AddFlowing(reach.Value, stack, instruction, 0, element, candidates, identified);
            }
        }

        return identified;
    }

    private static bool IsElementStore(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Stelem or CilCode.Stelem_Ref;
    }

    private static bool IsMonitorCall(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }
               && callee.DeclaringType?.IsTypeOf("System.Threading", "Monitor") == true;
    }

    // The entry, the virtual methods of classes the framework calls and delegate targets if the framework receives
    // delegates.
    private static HashSet<MethodDefinition> HostCalled(
        IEnumerable<TypeDefinition> called, MethodDefinition entry, IReadOnlySet<MethodDefinition> delegated)
    {
        HashSet<MethodDefinition> methods = new(delegated, ReferenceEqualityComparer.Instance) { entry };
        foreach (var type in called) methods.UnionWith(type.Methods.Where(method => method.IsVirtual));

        return methods;
    }

    private static HashSet<MethodDefinition> DelegatedMethods(ModuleDefinition module)
    {
        HashSet<MethodDefinition> targets = new(ReferenceEqualityComparer.Instance);
        var bodies = module.GetAllTypes().SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody).OfType<CilMethodBody>();
        foreach (var instruction in bodies.SelectMany(body => body.Instructions))
            if (instruction.OpCode.Code is CilCode.Ldftn or CilCode.Ldvirtftn
                && OwnDefinitions.FindMethod(instruction.Operand) is { } target)
                targets.Add(target);

        return targets;
    }

    // The slot is a framework parameter, receiver, field or array element or a host called method's return or out
    // argument.
    private static IEnumerable<(int Depth, TypeSignature? Slot)> PassedValues(
        CilInstruction instruction, StackProducers stack, IReadOnlySet<MethodDefinition> kept,
        MethodDefinition? calledByHost)
    {
        switch (instruction.OpCode.Code)
        {
            // A passed program delegate is a callback that the callback rule handles.
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj
                when instruction.Operand is IMethodDescriptor { Signature: { } signature } callee
                     && (OwnDefinitions.FindMethod(callee) is not { } own || kept.Contains(own))
                     && !IsDelegateInvoke(callee)
                     && !DelegateShape.IsDelegateConstructor(callee):
            {
                var parameters = Instantiated(callee)!.ParameterTypes;
                List<(int, TypeSignature?)> passed = [];
                for (var at = 0; at < parameters.Count; at++) passed.Add((parameters.Count - 1 - at, parameters[at]));
                // A base constructor's receiver is passed nowhere.
                if (signature.HasThis && instruction.OpCode.Code != CilCode.Newobj && callee.Name != ".ctor")
                    passed.Add((parameters.Count, ReceiverSlot(callee)));

                return passed;
            }

            case CilCode.Stfld or CilCode.Stsfld when instruction.Operand is IFieldDescriptor field
                                                      and not FieldDefinition:
                return [(0, field.Signature?.FieldType)];

            case CilCode.Stelem or CilCode.Stelem_Ref when ArrayElementOf(instruction, stack) is var element
                                                           && !IsOwnType(element):
                return [(0, element)];

            case CilCode.Ret when calledByHost?.Signature?.ReturnType is { } returned && !returned.IsVoid():
                return [(0, returned)];

            case CilCode.Stind_Ref or CilCode.Stobj when calledByHost is not null:
                return [(0, null)];

            default:
                return [];
        }
    }

    private static bool IsDelegateInvoke(IMethodDescriptor callee)
    {
        return callee.Name == DelegateShape.InvokeName
               && callee.DeclaringType?.ToTypeDefOrRef()?.ResolveDefinition() is { IsDelegate: true };
    }

    private static TypeSignature? ReceiverSlot(IMethodDescriptor callee)
    {
        return callee.DeclaringType switch
        {
            TypeSpecification { Signature: { } constructed } => constructed,
            ITypeDefOrRef named => named.ToTypeSignature(named.ResolveDefinition() is { IsValueType: true }),
            _ => null
        };
    }

    private static List<TypeSignature> ReadBackTypes(ModuleDefinition module, IReadOnlySet<MethodDefinition> kept)
    {
        List<TypeSignature> types = [];
        var bodies = module.GetAllTypes().SelectMany(type => type.Methods).Where(method => !kept.Contains(method))
            .Select(method => method.CilMethodBody).OfType<CilMethodBody>();
        foreach (var instruction in bodies.SelectMany(body => body.Instructions))
        {
            if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
                || instruction.Operand is not IMethodDescriptor callee
                || OwnDefinitions.FindMethod(callee) is not null
                || Instantiated(callee) is not { } signature)
                continue;

            if (IsOwnReference(signature.ReturnType)) types.Add(signature.ReturnType);
            foreach (var parameter in signature.ParameterTypes)
                if (parameter is ByReferenceTypeSignature { BaseType: var written } && IsOwnReference(written))
                    types.Add(written);
        }

        return types;
    }

    private static bool IsOwnReference(TypeSignature type)
    {
        return type is TypeDefOrRefSignature { Type: TypeDefinition { IsValueType: false } };
    }

    private static bool IsReadBack(TypeDefinition type, List<TypeSignature> readBack)
    {
        return readBack.Any(slot => CanHold(slot, type));
    }

    private static MethodSignature? Instantiated(IMethodDescriptor callee)
    {
        if (callee.Signature is not { } signature) return null;

        var owner = callee.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic
            : null;
        var arguments = (callee as MethodSpecification)?.Signature;

        return owner is null && arguments is null
            ? signature
            : signature.InstantiateGenericTypes(new GenericContext(owner, arguments));
    }

    private static TypeSignature? ArrayElementOf(CilInstruction store, StackProducers stack)
    {
        return stack.Find(store, 2) is { } array
               && StackProducers.TypeOf(array, stack.Body) is SzArrayTypeSignature { BaseType: var element }
            ? element
            : null;
    }

    private static bool IsOwnType(TypeSignature? type)
    {
        return type is TypeDefOrRefSignature { Type: TypeDefinition };
    }

    // All candidates are added when a producer's type is unknown. Data flow narrows object values.
    private static void AddFlowing(
        ObjectReach reach, StackProducers stack, CilInstruction instruction, int depth, TypeSignature? slot,
        List<TypeDefinition> candidates, HashSet<TypeDefinition> reaching)
    {
        var fitting = slot is null ? candidates : candidates.Where(candidate => CanHold(slot, candidate)).ToList();
        if (fitting.Count == 0) return;

        var reached = reach.ReachOf(stack.Body, instruction, depth);
        if (!reached.Kinds.HasFlag(ObjectKinds.Own)) return;
        if (!reached.Classes.Any)
            fitting = [.. fitting.Where(candidate => reached.Classes.Made.Contains(candidate))];
        if (fitting.Count == 0) return;

        var producers = stack.Producers(instruction, depth);
        if (producers is not { Count: > 0 })
        {
            reaching.UnionWith(fitting);
            return;
        }

        foreach (var producer in producers)
        {
            // A split call's type tests have already sent every class past a value marked as the host's.
            if (producer.OpCode.Code == CilCode.Ldnull
                || producer is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor marked }
                && HostObjectMark.IsHeld(marked))
                continue;

            var type = ProducedType(producer, stack.Body);
            reaching.UnionWith(type is null ? fitting : fitting.Where(candidate => CanHold(type, candidate)));
        }
    }

    // An address is read as the type it points at.
    private static TypeSignature? ProducedType(CilInstruction producer, CilMethodBody body)
    {
        if (producer is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
            && Instantiated(callee) is { } signature)
            return signature.ReturnType;

        // A box of a value contains no class object.
        if (producer is { OpCode.Code: CilCode.Box, Operand: ITypeDefOrRef boxed })
            return boxed.ToTypeSignature(boxed.ResolveDefinition() is not { IsValueType: false });

        return StackProducers.TypeOf(producer, body) ?? AddressedType(producer, body);
    }

    private static TypeSignature? AddressedType(CilInstruction address, CilMethodBody body)
    {
        return address.OpCode.Code switch
        {
            CilCode.Ldloca or CilCode.Ldloca_S => address.GetLocalVariable(body.LocalVariables).VariableType,
            CilCode.Ldarga or CilCode.Ldarga_S => (address.Operand as Parameter)?.ParameterType,
            CilCode.Ldflda or CilCode.Ldsflda => (address.Operand as IFieldDescriptor)?.Signature?.FieldType,
            _ => null
        };
    }

    // A delegate made over an instance method may call it on an object of that class.
    private static HashSet<TypeDefinition> DelegateTargets(ModuleDefinition module)
    {
        HashSet<TypeDefinition> targets = new(ReferenceEqualityComparer.Instance);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.OpCode.Code is CilCode.Ldftn or CilCode.Ldvirtftn
                    && OwnDefinitions.FindMethod(instruction.Operand) is { IsStatic: false, DeclaringType: { } owner })
                    targets.Add(owner);
        }

        return targets;
    }

    private static bool Carries(TypeSignature passed, TypeDefinition type)
    {
        if (PassedDelegates.OpenInvokeOf(passed) is not { } invoke) return true;

        if (passed is GenericInstanceTypeSignature generic)
            invoke = invoke.InstantiateGenericTypes(GenericContext.FromType(generic));

        return CanHold(invoke.ReturnType, type) || invoke.ParameterTypes.Any(parameter => CanHold(parameter, type));
    }

    private static bool CanHold(TypeSignature slot, TypeDefinition type)
    {
        return slot switch
        {
            GenericParameterSignature => true,
            TypeSpecificationSignature wrapper
                when wrapper is ByReferenceTypeSignature or SzArrayTypeSignature or ArrayTypeSignature =>
                CanHold(wrapper.BaseType, type),
            GenericInstanceTypeSignature generic =>
                generic.TypeArguments.Any(argument => CanHold(argument, type)) || Views(type, slot),
            _ => slot.IsTypeOf("System", "Object") || Views(type, slot)
        };
    }

    private static bool Views(TypeDefinition type, TypeSignature slot)
    {
        var name = slot.FullName;
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
            if (level.FullName == name || level.BaseType?.FullName == name
                                       || level.Interfaces.Any(one => one.Interface?.FullName == name))
                return true;

        return false;
    }

    private static HashSet<TypeDefinition> Made(ModuleDefinition module, IReadOnlySet<MethodDefinition> kept)
    {
        HashSet<TypeDefinition> made = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body || kept.Contains(method)) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Newobj, Operand: MethodDefinition { DeclaringType: { } built } })
                    made.Add(built);
        }

        return made;
    }

    private static HashSet<TypeDefinition> ReplacedBy(ModuleDefinition module)
    {
        HashSet<TypeDefinition> replaced = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is not MethodSpecification { Signature: { } instance } called
                    || !AsyncBuilderMarshal.IsBuilder(called.DeclaringType))
                    continue;

                foreach (var argument in instance.TypeArguments)
                    if (AsyncBuilderMarshal.IsStateMachine(argument)
                        && argument is TypeDefOrRefSignature { Type: TypeDefinition machine })
                        replaced.Add(machine);
            }
        }

        return replaced;
    }

    private static bool CanHaveHolder(TypeDefinition type, IReadOnlySet<TypeDefinition> replaced)
    {
        if (type.IsValueType || type.IsInterface || type.GenericParameters.Count > 0) return false;

        // A state machine passed by reference to an async builder gets a stand-in. One the framework also reaches
        // through its own interface is an ordinary host object class.
        if (type.Interfaces.Any(IsStateMachineContract)
            && type.Interfaces.All(one => IsStateMachineContract(one) || one.Interface is TypeDefinition)
            && replaced.Contains(type))
            return false;

        for (var outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType)
            if (outer.GenericParameters.Count > 0)
                return false;

        for (var level = type; level is not null;)
        {
            if (level.BaseType is null) return false;
            if (level.BaseType.IsTypeOf("System", "Object")) return true;

            // A framework base with state is built on the holder by its own constructor through a shim.
            if (level.BaseType is not TypeDefinition next) return FrameworkBaseState.HoldsState(level.BaseType);
            if (next.GenericParameters.Count > 0) return false;

            level = next;
        }

        return false;
    }

    private static bool IsStateMachineContract(InterfaceImplementation implemented)
    {
        return implemented.Interface?.IsTypeOf("System.Runtime.CompilerServices", "IAsyncStateMachine") == true;
    }

    /// <summary>Determines whether a class of the module derives from the framework's exception.</summary>
    public static bool IsFault(TypeDefinition type)
    {
        if (type.IsValueType || type.IsInterface || type.GenericParameters.Count > 0) return false;

        for (var outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType)
            if (outer.GenericParameters.Count > 0)
                return false;

        for (var level = type; level is not null;)
        {
            if (level.BaseType is null) return false;
            if (FrameworkBaseState.IsMessageBase(level.BaseType)) return true;
            if (level.BaseType is not TypeDefinition next || next.GenericParameters.Count > 0) return false;

            level = next;
        }

        return false;
    }

    private static bool IsFrameworkFacing(TypeDefinition type)
    {
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
        {
            if (level.BaseType is { } framework and not TypeDefinition && FrameworkBaseState.HoldsState(framework))
                return true;

            if (level.Interfaces.Any(one => one.Interface is not TypeDefinition && !OverModuleStruct(one.Interface)))
                return true;

            foreach (var method in level.Methods)
                if (method is { IsVirtual: true, IsNewSlot: false, IsAbstract: false }
                    && !DeclaredAbove(level, method) && !OwnObjectTextRewrite.IsWrittenText(method))
                    return true;
        }

        return false;
    }

    private static bool OverModuleStruct(ITypeDefOrRef? contract)
    {
        return contract is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
               && instance.TypeArguments.Any(NamesModuleStruct);
    }

    private static bool NamesModuleStruct(TypeSignature argument)
    {
        return argument switch
        {
            TypeDefOrRefSignature { Type: TypeDefinition { IsValueType: true, IsEnum: false } } => true,
            GenericInstanceTypeSignature generic => generic.GenericType is TypeDefinition { IsValueType: true, IsEnum: false }
                                                    || generic.TypeArguments.Any(NamesModuleStruct),
            TypeSpecificationSignature wrapper => NamesModuleStruct(wrapper.BaseType),
            _ => false
        };
    }

    private static bool DeclaredAbove(TypeDefinition level, MethodDefinition member)
    {
        for (var above = level.BaseType as TypeDefinition; above is not null; above = above.BaseType as TypeDefinition)
            foreach (var method in above.Methods)
                if (method.IsVirtual && method.Name == member.Name
                                     && method.Parameters.Count == member.Parameters.Count)
                    return true;

        return false;
    }

    private static void Gather(TypeDefinition type, List<ITypeDefOrRef> contracts, HashSet<string> gathered)
    {
        foreach (var implemented in type.Interfaces)
            Gather(implemented.Interface, contracts, gathered);

        // A holder is also an object of each framework base below Object.
        for (var level = type.BaseType;
             level is not null and not TypeDefinition && FrameworkBaseState.HoldsState(level);)
        {
            Gather(level, contracts, gathered);

            var generic = level is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
                ? instance
                : null;
            var above = level.ResolveDefinition()?.BaseType;
            level = generic is null || above is null
                ? above
                : above.ToTypeSignature(false)
                    .InstantiateGenericTypes(new AsmResolver.DotNet.Signatures.GenericContext(generic, null))
                    .ToTypeDefOrRef();
        }
    }

    private static void Gather(ITypeDefOrRef? contract, List<ITypeDefOrRef> contracts, HashSet<string> gathered)
    {
        if (contract?.FullName is not { } name || !gathered.Add(name)) return;

        contracts.Add(contract);

        contract.Resolve((contract as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);
        if (definition is null) return;

        var generic = contract is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? instance
            : null;

        foreach (var extended in definition.Interfaces)
        {
            if (extended.Interface is not { } inherited) continue;

            Gather(
                generic is null
                    ? inherited
                    : inherited.ToTypeSignature(false).InstantiateGenericTypes(new AsmResolver.DotNet.Signatures.GenericContext(generic, null))
                        .ToTypeDefOrRef(),
                contracts,
                gathered);
        }
    }
}
