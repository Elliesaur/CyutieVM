using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Resolves value types of the module to their <see cref="StructShape" /> and caches them for one lift.
/// </summary>
internal sealed class StructShapeResolver
{
    private readonly Dictionary<Instantiation, StructShape> _genericStructShapeCache = [];

    private readonly HashSet<Instantiation> _genericStructShapeResolving = [];

    private readonly Dictionary<TypeDefinition, StructShape> _structShapeCache = [];

    private readonly HashSet<TypeDefinition> _structShapeResolving = [];

    private readonly Func<CilInstruction?, string, Exception> _unsupported;

    internal StructShapeResolver(Func<CilInstruction?, string, Exception> unsupported)
    {
        _unsupported = unsupported;
    }

    internal StructShape? StructShapeOf(TypeSignature type)
    {
        if (NullableShape.WrappedTypeOf(type) is { } wrapped) return NullableShape.Of(wrapped);

        return StructFieldAccess.StructTypeOf(type) is { } typeDef
            ? StructShapeOfType(typeDef)
            : StructFieldAccess.GenericStructInstantiationOf(type) is { } instantiation
                ? GetInstantiationShape(instantiation)
                : null;
    }

    internal StructShape GetInstantiationShape(Instantiation instantiation)
    {
        if (_genericStructShapeCache.TryGetValue(instantiation, out var cached)) return cached;
        if (_genericStructShapeResolving.Count >= GenericInstantiationClosure.MaxDepth)
            throw _unsupported(null,
                $"Generic instantiation nesting exceeded the depth cap ({GenericInstantiationClosure.MaxDepth}) "
                + $"resolving '{instantiation.Def.Name}'.");
        if (!_genericStructShapeResolving.Add(instantiation))
            throw _unsupported(null,
                $"A cyclic generic instantiation graph ('{instantiation.Def.Name}' re-entered while its own nested "
                + $"fields were still resolving) is not supported.");
        var shape = StructShape.FromTypeDefinition(
            (TypeDefinition)instantiation.Def, instantiation.Context,
            StructShapeOfType, GetInstantiationShape);
        _genericStructShapeResolving.Remove(instantiation);
        _genericStructShapeCache[instantiation] = shape;
        return shape;
    }

    /// <summary>
    ///     Like <see cref="StructShapeOf" /> for a <see cref="TypeDefinition" /> already known to be a value type.
    /// </summary>
    internal StructShape StructShapeOfType(TypeDefinition typeDef)
    {
        if (_structShapeCache.TryGetValue(typeDef, out var cached)) return cached;
        if (!_structShapeResolving.Add(typeDef))
            throw _unsupported(null,
                $"A cyclic struct-field graph (type '{typeDef.FullName}' re-entered while its own nested fields were "
                + $"still resolving) is not supported.");
        var shape = StructShape.FromTypeDefinition(typeDef, nested: StructShapeOfType);
        _structShapeResolving.Remove(typeDef);
        _structShapeCache[typeDef] = shape;
        return shape;
    }
}
