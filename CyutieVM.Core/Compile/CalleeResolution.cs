using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Generics;

namespace CyutieVM.Core.Compile;

/// <summary>Resolves call operands to methods and program slots.</summary>
internal sealed class CalleeResolution
{
    private readonly IReadOnlyDictionary<MethodDefinition, int> _methodIndex;
    private readonly IReadOnlySet<MethodDefinition> _placedAtALevel;
    private readonly IReadOnlyDictionary<Instantiation, MethodDefinition> _specializedByInstantiation;
    private readonly SpecializedTypes _specializedTypes;

    public CalleeResolution(
        IReadOnlyDictionary<Instantiation, MethodDefinition> specializedByInstantiation,
        SpecializedTypes specializedTypes,
        IReadOnlyDictionary<MethodDefinition, int> methodIndex,
        IReadOnlySet<MethodDefinition> placedAtALevel)
    {
        _specializedByInstantiation = specializedByInstantiation;
        _specializedTypes = specializedTypes;
        _methodIndex = methodIndex;
        _placedAtALevel = placedAtALevel;
    }

    /// <summary>Resolves a generic method call operand to the clone this compile built for it.</summary>
    public IMethodDescriptor Generic(IMethodDescriptor descriptor)
    {
        if (descriptor is MethodSpecification { Method: MethodDefinition openMethod, Signature: { } signature }
            && _specializedByInstantiation.TryGetValue(
                new Instantiation(openMethod, [.. signature.TypeArguments]), out var clone))
            return clone;

        return descriptor;
    }

    public IMethodDescriptor ForLowering(IMethodDescriptor descriptor)
    {
        if (descriptor.DeclaringType is not TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition openType } typeSignature
            })
            return Generic(descriptor);

        if (!_specializedTypes.TryCloneOf(openType, [.. typeSignature.TypeArguments], out var typeClone))
            return Generic(descriptor);

        var parameterCount = descriptor.Signature?.ParameterTypes.Count ?? -1;
        return typeClone.Methods.FirstOrDefault(candidate =>
                   candidate.Name == descriptor.Name
                   && candidate.Signature?.ParameterTypes.Count == parameterCount)
               ?? Generic(descriptor);
    }

    public int? SlotOf(IMethodDescriptor descriptor)
    {
        return Generic(descriptor) is MethodDefinition target && _methodIndex.TryGetValue(target, out var slot)
            ? slot
            : null;
    }

    /// <summary>
    ///     Gets the program slot a call operand names. Returns <c>null</c> for a method placed at a level.
    /// </summary>
    public int? GetSlot(IMethodDescriptor descriptor)
    {
        return Generic(descriptor) is MethodDefinition placed && _placedAtALevel.Contains(placed)
            ? null
            : SlotOf(descriptor);
    }
}
