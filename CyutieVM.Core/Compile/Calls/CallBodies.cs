using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Finds the body a call runs when only one is possible.</summary>
internal sealed class CallBodies
{
    private readonly Dictionary<int, TypeDefinition> _byTypeId = [];
    private readonly Func<int, IMethodDescriptor, MethodDefinition?> _explicitly;
    private readonly Dictionary<MethodDefinition, bool> _overridden = new(ReferenceEqualityComparer.Instance);

    public CallBodies(IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        foreach (var (type, shape) in objectShapes) _byTypeId[shape.TypeId] = type;
        _explicitly = InterfaceImplementations.BodyFor(objectShapes);
    }

    /// <summary>
    ///     Returns the body a call is certain to run or <c>null</c>. A dispatching call on an overridden method needs a
    ///     receiver of a proven class.
    /// </summary>
    public MethodDefinition? BodyOf(IMethodDescriptor callee, bool dispatches, int? receiver)
    {
        var named = OwnDefinitions.FindMethod(callee);
        if (!dispatches || named is { IsVirtual: false }) return named;

        if (receiver is { } typeId)
            return _explicitly(typeId, callee)
                   ?? (named is not null && _byTypeId.TryGetValue(typeId, out var type) ? Override(type, named) : null);

        return named is { IsAbstract: false, DeclaringType.IsInterface: false } && !IsOverridden(named) ? named : null;
    }

    // Finds the nearest override up to the declaring class. A matching newslot method starts its own slot. Ties,
    // matches that need an instantiation and an unreachable declaring class give null.
    private static MethodDefinition? Override(TypeDefinition type, MethodDefinition method)
    {
        MethodDefinition? found = null;
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
        {
            if (ReferenceEquals(level, method.DeclaringType)) return found ?? method;

            var candidates = level.Methods.Where(candidate => IsSameSlotName(candidate, method)).ToList();
            if (candidates.Any(candidate => !IsExactSignature(candidate, method)
                                            && (MentionsGenerics(candidate) || MentionsGenerics(method))))
                return null;

            var exact = candidates.Where(candidate => IsExactSignature(candidate, method)).ToList();
            if (exact.Count > 1) return null;
            if (exact is not [var one]) continue;

            if (one.IsNewSlot) found = null;
            else found ??= one;
        }

        return null;
    }

    // Whether a subclass in the module may override the method. Any doubt counts as an override.
    private bool IsOverridden(MethodDefinition method)
    {
        if (_overridden.TryGetValue(method, out var known)) return known;

        var overridden = method is { IsVirtual: true, IsFinal: false }
                         && method.DeclaringType is { IsSealed: false } declaring
                         && declaring.DeclaringModule is { } module
                         && module.GetAllTypes().Any(type => MayDeriveFrom(type, declaring)
                                               && (type.Methods.Any(candidate => IsSameSlotName(candidate, method)
                                                                                 && !candidate.IsNewSlot)
                                                   || type.MethodImplementations.Any(implemented =>
                                                       implemented.Declaration?.Name == method.Name)));
        _overridden[method] = overridden;
        return overridden;
    }

    // A generic base class cannot be followed and may derive from the type.
    private static bool MayDeriveFrom(TypeDefinition type, TypeDefinition declaring)
    {
        for (var level = type.BaseType; level is not null;)
        {
            if (level is not TypeDefinition own) return level is TypeSpecification;
            if (ReferenceEquals(own, declaring)) return true;

            level = own.BaseType;
        }

        return false;
    }

    private static bool IsSameSlotName(MethodDefinition candidate, MethodDefinition method)
    {
        return candidate.IsVirtual
               && candidate.Name == method.Name
               && candidate.Parameters.Count == method.Parameters.Count;
    }

    private static bool IsExactSignature(MethodDefinition candidate, MethodDefinition method)
    {
        return candidate.Signature is { } mine && method.Signature is { } theirs
                                              && mine.ParameterTypes.SequenceEqual(theirs.ParameterTypes,
                                                  SignatureComparer.Default);
    }

    private static bool MentionsGenerics(MethodDefinition method)
    {
        return method.Signature?.ParameterTypes.Any(MentionsGenerics) == true;
    }

    private static bool MentionsGenerics(TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(MentionsGenerics),
            TypeSpecificationSignature wrapper => MentionsGenerics(wrapper.BaseType),
            _ => false
        };
    }
}
