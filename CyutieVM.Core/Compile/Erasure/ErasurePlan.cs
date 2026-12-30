using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>
///     Decides which methods, static fields and types erasure removes.
/// </summary>
internal sealed class ErasurePlan
{
    // RVA fields whose data a virtualized body has baked into its instructions.
    private readonly HashSet<FieldDefinition> _bakedRvaFields;
    private readonly HashSet<MethodDefinition> _closedSlots = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlySet<MethodDefinition>? _keep;
    private readonly HashSet<TypeDefinition> _madeTypes = new(ReferenceEqualityComparer.Instance);
    private readonly ModuleDefinition _module;
    private readonly TypeDefinition? _moduleType;
    private readonly bool _publishes;
    private readonly RetainedReferences _retained;
    private readonly SignatureComparer _signatures = new();
    private readonly HashSet<MethodDefinition> _virtualizedMethods;
    private readonly IReadOnlyList<MethodDefinition> _virtualizedInOrder;
    private readonly HashSet<TypeDefinition> _visitingNested = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MethodDefinition> _walkedMethods = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeDefinition> _walkedTypes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeDefinition> _liveTypes = new(ReferenceEqualityComparer.Instance);

    public ErasurePlan(
        ModuleDefinition module,
        IReadOnlyList<MethodDefinition> virtualized,
        IReadOnlySet<MethodDefinition>? keep,
        RetainedReferences retained,
        bool publishes)
    {
        _module = module;
        _virtualizedInOrder = virtualized;
        _retained = retained;
        _keep = keep;
        _publishes = publishes;
        _virtualizedMethods = new HashSet<MethodDefinition>(virtualized, ReferenceEqualityComparer.Instance);
        _bakedRvaFields = new HashSet<FieldDefinition>(
            virtualized.SelectMany(RvaFieldInit.BakedFields),
            ReferenceEqualityComparer.Instance);
        _moduleType = module.GetModuleType();
    }

    public void Resolve()
    {
        // A walk can pin a former candidate that then has to be walked too. The loop terminates because the walked sets
        // only grow.
        var progressed = true;
        while (progressed)
        {
            progressed = false;

            foreach (var method in _virtualizedInOrder)
            {
                if (_walkedMethods.Contains(method) || WillRemove(method) || IsDormantImplementation(method)) continue;
                _walkedMethods.Add(method);
                _retained.WalkRetainedBody(method);
                progressed = true;
            }

            foreach (var type in _module.GetAllTypes())
            {
                if (_walkedTypes.Contains(type) || IsRemovalCandidate(type)) continue;
                _walkedTypes.Add(type);
                _retained.WalkRetainedType(type);
                progressed = true;
            }

            // The interface bodies of a type are only walked once an instance of it can exist.
            foreach (var type in _walkedTypes.Where(type => !_liveTypes.Contains(type)).ToList())
                if (HasInstances(type))
                    progressed |= MarkLive(type);

            // This is part of the fixpoint because a pinned override can refer to more members.
            foreach (var slot in _retained.NamedMethods())
                if (PinOverridesOf(slot))
                    progressed = true;

            foreach (var type in _module.GetAllTypes())
                if (PinDispatchedMembersOf(type))
                    progressed = true;
        }
    }

    public bool WillRemove(MethodDefinition method)
    {
        return _virtualizedMethods.Contains(method)
               && !_retained.Names(method)
               && _keep?.Contains(method) != true
               && !IsDormantImplementation(method);
    }

    /// <summary>
    ///     Determines whether a method only fills an interface slot of a type with no possible instance. Such a method
    ///     ships a body that refuses.
    /// </summary>
    public bool WillRefuse(MethodDefinition method)
    {
        return IsDormantImplementation(method);
    }

    /// <summary>
    ///     Determines whether a method is an uncalled member of the module's own interface. The eraser strips it and
    ///     keeps the interface as a marker.
    /// </summary>
    public bool WillStrip(MethodDefinition method)
    {
        return RetainedReferences.IsOwnInterfaceMember(method) && !_retained.Names(method);
    }

    public bool WillRemoveField(FieldDefinition field)
    {
        return field.IsStatic
               && !Watermark.IsWatermark(field)
               && !_retained.Names(field)
               && field.DeclaringType is { } fieldOwner
               && (IsDeadLiteral(field)
                   || fieldOwner.Methods.Any(WillRemove)
                   || _bakedRvaFields.Contains(field)
                   || IsCacheHolder(fieldOwner));
    }

    private bool IsDeadLiteral(FieldDefinition field)
    {
        if (!field.IsLiteral || field.DeclaringType is not { } owner || owner.IsEnum) return false;

        return !_publishes || !IsPublished(field);
    }

    private static bool IsPublished(FieldDefinition field)
    {
        if (!field.IsPublic) return false;

        for (var type = field.DeclaringType; type is not null; type = type.DeclaringType)
            if (!(type.IsPublic || type.IsNestedPublic))
                return false;

        return true;
    }

    // The compiler's cache holder for delegates has no methods to dissolve. Its statics are dead unless a surviving
    // body uses them.
    private static bool IsCacheHolder(TypeDefinition type)
    {
        return type.Methods.Count == 0
               && type.DeclaringType is not null
               && type.Name?.ToString() is { Length: > 0 } name
               && name[0] == '<';
    }

    public bool IsRemovalCandidate(TypeDefinition type)
    {
        if (!_visitingNested.Add(type))
            return false;
        try
        {
            return !ReferenceEquals(type, _moduleType)
                   && (RunsNothing(type) || (HasRemovedMember(type) && type.Methods.All(WillRemove)))
                   && type.NestedTypes.All(IsRemovalCandidate)
                   && !_retained.Names(type);
        }
        finally
        {
            _visitingNested.Remove(type);
        }
    }

    // Delegate types and interfaces without default bodies have no code to dissolve. They go when nothing retained
    // refers to them.
    private bool RunsNothing(TypeDefinition type)
    {
        return (DelegateShape.DerivesFromDelegate(type) || type.IsInterface)
               && type.Methods.All(method => method.CilMethodBody is null && _keep?.Contains(method) != true);
    }

    // A type without methods counts if it is a value type or all its fields are removed.
    private bool HasRemovedMember(TypeDefinition type)
    {
        return type.Methods.Count == 0
            ? type.IsValueType || type.Fields.All(WillRemoveField)
            : type.Methods.Any(WillRemove);
    }

    // No operand refers to a derived override. A surviving type that lost one would fail to load or run the base
    // method.
    private bool PinOverridesOf(MethodDefinition slot)
    {
        if (!slot.IsVirtual
            || slot.DeclaringType is not { } declaring
            || slot.Signature is not { } target
            || !_closedSlots.Add(slot))
            return false;

        var pinned = false;
        foreach (var type in _module.GetAllTypes())
        {
            // An explicit implementation refers to the slot it fills and may have any name.
            foreach (var implementation in type.MethodImplementations)
                if (implementation.Body is MethodDefinition body && !_retained.Names(body)
                                                                 && ReferenceEquals(
                                                                     OwnDefinitions.FindMethod(
                                                                         implementation.Declaration), slot))
                {
                    _retained.Pin(body);
                    pinned = true;
                }

            if (ReferenceEquals(type, declaring) || !TypeHierarchy.Inherits(type, declaring)) continue;

            foreach (var candidate in type.Methods)
            {
                if (!candidate.IsVirtual
                    || candidate.Name != slot.Name
                    || candidate.Signature is not { } signature
                    || !_signatures.Equals(signature, target)
                    || _retained.Names(candidate))
                    continue;

                _retained.Pin(candidate);
                pinned = true;
            }
        }

        return pinned;
    }

    // The host calls these through the method table without any operand referring to them. A type that can be created
    // keeps every member that fills a slot.
    private bool PinDispatchedMembersOf(TypeDefinition type)
    {
        if (_madeTypes.Contains(type) || !CanBeCreated(type)) return false;
        _madeTypes.Add(type);

        var pinned = false;
        foreach (var method in type.Methods)
        {
            if (!method.IsVirtual || method.IsAbstract || _retained.Names(method)) continue;

            _retained.Pin(method);
            pinned = true;
        }

        return pinned;
    }

    private bool IsDormantImplementation(MethodDefinition method)
    {
        return _virtualizedMethods.Contains(method)
               && method.DeclaringType is { } owner
               && _walkedTypes.Contains(owner)
               && !_liveTypes.Contains(owner)
               && !_retained.Names(method)
               && _keep?.Contains(method) != true
               && RetainedReferences.ForeignImplementations(owner).Any(impl => ReferenceEquals(impl.Body, method));
    }

    // Reflection can make an instance from a loaded token without any constructor.
    private bool HasInstances(TypeDefinition type)
    {
        return type.IsValueType
               || _retained.LoadsToken(type)
               || type.Methods.Any(method => method is { IsConstructor: true, IsStatic: false } && !WillRemove(method));
    }

    // A live class makes all of its base classes in the module live.
    private bool MarkLive(TypeDefinition type)
    {
        var marked = false;
        for (TypeDefinition? level = type; level is not null; level = OwnDefinitions.FindType(level.BaseType))
        {
            if (!_liveTypes.Add(level)) break;

            _retained.WalkImplementations(level);
            marked = true;
        }

        return marked;
    }

    // A signature alone does not make a value type creatable.
    private bool CanBeCreated(TypeDefinition type)
    {
        if (!_retained.Names(type)) return false;

        return type.IsValueType
            ? _retained.IsNamedByBody(type)
            : type.Methods.Any(method => method is { IsConstructor: true, IsStatic: false }
                                         && _retained.Names(method));
    }
}
