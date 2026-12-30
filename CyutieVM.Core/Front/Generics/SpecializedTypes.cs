using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Generics;

/// <summary>The clones of the generic reference types that cannot share the open definition's shape.</summary>
internal sealed class SpecializedTypes
{
    private readonly Dictionary<Instantiation, TypeDefinition> _clones;
    private readonly HashSet<TypeDefinition> _dissolved;
    private readonly Dictionary<Instantiation, TypeShape> _shapes;

    private SpecializedTypes(
        Dictionary<Instantiation, TypeDefinition> clones,
        Dictionary<Instantiation, TypeShape> shapes,
        HashSet<TypeDefinition> dissolved)
    {
        _clones = clones;
        _shapes = shapes;
        _dissolved = dissolved;
    }

    public static SpecializedTypes Empty { get; } = new(
        [], [], new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance));

    public IReadOnlyDictionary<Instantiation, TypeDefinition> Clones => _clones;

    public IReadOnlyDictionary<Instantiation, TypeShape> Shapes => _shapes;

    /// <summary>
    ///     Gets the open generic types with no shared instantiation. Their methods are never blob call targets.
    /// </summary>
    public IReadOnlySet<TypeDefinition> DissolvedOpenTypes => _dissolved;

    public static SpecializedTypes Build(
        IEnumerable<Instantiation> instantiations,
        ref int nextTypeId,
        Func<MethodDefinition, int> dispatchIndexOf,
        Func<IReadOnlyList<(TypeDefinition Clone, TypeShape Shape)>, bool> accept)
    {
        Dictionary<Instantiation, TypeDefinition> clones = [];
        Dictionary<Instantiation, TypeShape> shapes = [];
        var taken = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);
        var shared = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);
        var rejected = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);

        HashSet<Instantiation> built = [];
        foreach (var instantiation in instantiations)
        {
            if (instantiation.Def is not TypeDefinition openType) continue;
            if (openType.IsValueType) continue;

            // An argument that is itself a parameter comes from inside the definition's own body. It neither clones nor
            // keeps the definition.
            if (!instantiation.TypeArgs.All(IsFullyConcrete)) continue;

            if (!GenericSharing.Specializes(instantiation))
            {
                shared.Add(openType);
                continue;
            }

            // The whole family is built, shaped and probed together whichever member comes first.
            var head = new Instantiation(GenericTypeSpecializer.FamilyHead(openType), instantiation.TypeArgs);
            if (!built.Add(head)) continue;

            List<(TypeDefinition Open, Instantiation Instantiation, TypeDefinition Clone, TypeShape Shape)> family = [];
            var firstTypeId = nextTypeId;
            foreach (var (open, clone) in GenericTypeSpecializer.SpecializeFamily(head))
                if (!open.IsValueType)
                    family.Add((open, new Instantiation(open, instantiation.TypeArgs), clone,
                        TypeShapeBuilder.FromTypeDefinition(clone, nextTypeId++, dispatchIndexOf)));

            if (!accept([.. family.Select(member => (member.Clone, member.Shape))]))
            {
                nextTypeId = firstTypeId;
                foreach (var member in family) rejected.Add(member.Open);
                continue;
            }

            foreach (var member in family)
            {
                clones[member.Instantiation] = member.Clone;
                shapes[member.Instantiation] = member.Shape;
                taken.Add(member.Open);
            }
        }

        // A shared or rejected instantiation keeps the open definition alive because its sites still refer to it.
        taken.ExceptWith(shared);
        taken.ExceptWith(rejected);

        return new SpecializedTypes(clones, shapes, taken);
    }

    public bool TryShapeOf(
        TypeDefinition openType, IReadOnlyList<TypeSignature> typeArgs, out TypeShape shape)
    {
        return _shapes.TryGetValue(new Instantiation(openType, typeArgs), out shape!);
    }

    /// <summary>Returns the clone or module definition that a type operand allocates and tests against.</summary>
    public TypeDefinition? DefinitionOf(ITypeDefOrRef type)
    {
        return type is TypeSpecification
               {
                   Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition open } generic
               }
               && _clones.TryGetValue(new Instantiation(open, [.. generic.TypeArguments]), out var clone)
            ? clone
            : OwnDefinitions.FindType(type);
    }

    public bool TryCloneOf(
        TypeDefinition openType, IReadOnlyList<TypeSignature> typeArgs, out TypeDefinition clone)
    {
        return _clones.TryGetValue(new Instantiation(openType, typeArgs), out clone!);
    }

    private static bool IsFullyConcrete(TypeSignature signature)
    {
        return signature switch
        {
            GenericParameterSignature => false,
            GenericInstanceTypeSignature gi => gi.TypeArguments.All(IsFullyConcrete),
            TypeSpecificationSignature spec => IsFullyConcrete(spec.BaseType),
            _ => true
        };
    }
}
