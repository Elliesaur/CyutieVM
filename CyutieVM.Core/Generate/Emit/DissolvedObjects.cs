using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes which types have their objects dissolved in this build.</summary>
internal sealed class DissolvedObjects
{
    private readonly IReadOnlySet<TypeDefinition> _types;

    private DissolvedObjects(IReadOnlySet<TypeDefinition> types, HostObjectTypes held)
    {
        _types = types;
        HolderTypes = held;
    }

    public static DissolvedObjects None { get; } =
        new(new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance), HostObjectTypes.None);

    /// <summary>Gets the classes whose dissolved objects the host receives holders for.</summary>
    public HostObjectTypes HolderTypes { get; }

    public static DissolvedObjects Of(IReadOnlyDictionary<TypeDefinition, TypeShape> shapes, HostObjectTypes? held = null)
    {
        HashSet<TypeDefinition> dissolved = new(ReferenceEqualityComparer.Instance);
        foreach (var (type, shape) in shapes)
            if (!shape.DispatchTargets.Contains(TypeShapeBuilder.FallenOverrideSlot))
                dissolved.Add(type);

        return new DissolvedObjects(dissolved, held ?? HostObjectTypes.None);
    }

    public bool Dissolves(TypeSignature declared)
    {
        return declared is TypeDefOrRefSignature { Type: TypeDefinition type } && _types.Contains(type);
    }
}
