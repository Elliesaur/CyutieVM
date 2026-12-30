using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Builds a concrete <see cref="TypeDefinition" /> for a generic type <see cref="Instantiation" />.</summary>
internal sealed class GenericTypeSpecializer
{
    // A clone is in no module. Lookups use the open definition it came from.
    private static readonly ConditionalWeakTable<TypeDefinition, TypeDefinition> Origins = new();

    private readonly Dictionary<TypeDefinition, TypeDefinition> _clones = new(ReferenceEqualityComparer.Instance);
    private readonly Instantiation _instantiation;

    private GenericTypeSpecializer(Instantiation instantiation)
    {
        _instantiation = instantiation;
    }

    public static TypeDefinition Specialize(Instantiation instantiation)
    {
        return SpecializeFamily(instantiation)[0].Clone;
    }

    /// <summary>
    ///     Builds the concrete type for an instantiation and for the types nested over its parameters. The instantiated
    ///     type is first.
    /// </summary>
    public static IReadOnlyList<(TypeDefinition Open, TypeDefinition Clone)> SpecializeFamily(
        Instantiation instantiation)
    {
        if (instantiation.Def is not TypeDefinition openType)
            throw new InvalidOperationException(
                "Only a generic type instantiation can be specialized by GenericTypeSpecializer.");

        var module = openType.DeclaringModule
                     ?? throw new InvalidOperationException(
                         $"Generic type '{openType.Name}' has no declaring module.");

        var cloned = new MemberCloner(module).Include(openType).Clone();
        var specializer = new GenericTypeSpecializer(instantiation);

        // The compiler's nested lambda caches, closures and iterators redeclare the class's parameters.
        foreach (var open in Family(openType))
        {
            var clone = (TypeDefinition)cloned.GetClonedMember(open);
            specializer._clones[open] = clone;
            specializer._clones[clone] = clone;
            Origins.AddOrUpdate(clone, open);
        }

        // Every signature must be retyped before any body because bodies find members by their retyped signatures.
        var family = specializer._clones.Values.Distinct().ToList();
        foreach (var type in family) specializer.RetypeSignatures(type);
        foreach (var method in family.SelectMany(type => type.Methods)) specializer.RetypeBody(method);

        // The receiver's type still refers to the type's parameters until the parameter collection is read again.
        foreach (var type in family)
        {
            type.GenericParameters.Clear();
            foreach (var method in type.Methods) method.Parameters.PullUpdatesFromMethodSignature();
        }

        return [.. Family(openType).Select(open => (open, specializer._clones[open]))];
    }

    /// <summary>Returns the module of a type or of a specialized clone's open definition.</summary>
    public static ModuleDefinition? ModuleOf(TypeDefinition type)
    {
        return type.DeclaringModule ?? (Origins.TryGetValue(type, out var open) ? open.DeclaringModule : null);
    }

    /// <summary>
    ///     Returns the outermost class a type is nested in over the same parameters and every type nested in it over
    ///     them.
    /// </summary>
    public static IEnumerable<TypeDefinition> FamilyOf(TypeDefinition type)
    {
        return Family(FamilyHead(type));
    }

    /// <summary>Returns the outermost class a type is nested in over the same parameters.</summary>
    public static TypeDefinition FamilyHead(TypeDefinition type)
    {
        var head = type;
        while (head.DeclaringType is { } outer && outer.GenericParameters.Count == type.GenericParameters.Count)
            head = outer;

        return head;
    }

    public static bool SpecializesNested(TypeDefinition openType)
    {
        return Family(openType).Count() == 1 + Nested(openType).Count();
    }

    private static IEnumerable<TypeDefinition> Family(TypeDefinition openType)
    {
        yield return openType;

        foreach (var nested in Nested(openType))
            if (nested.GenericParameters.Count == openType.GenericParameters.Count)
                yield return nested;
    }

    private static IEnumerable<TypeDefinition> Nested(TypeDefinition type)
    {
        foreach (var nested in type.NestedTypes)
        {
            yield return nested;

            foreach (var inner in Nested(nested))
                yield return inner;
        }
    }

    private void RetypeSignatures(TypeDefinition type)
    {
        // A type that becomes a clone is referred to by the definition itself.
        if (type.BaseType is TypeSpecification { Signature: { } baseType })
            type.BaseType = Type(baseType).ToTypeDefOrRef();

        foreach (var implemented in type.Interfaces)
            if (implemented.Interface is TypeSpecification { Signature: { } contract })
                implemented.Interface = Type(contract).ToTypeDefOrRef();

        for (var at = 0; at < type.MethodImplementations.Count; at++)
        {
            var implementation = type.MethodImplementations[at];
            if (implementation.Declaration is MemberReference
                {
                    Parent: TypeSpecification { Signature: { } owner }, Signature: MethodSignature signature
                } declared)
                type.MethodImplementations[at] = new MethodImplementation(
                    new MemberReference(new TypeSpecification(Type(owner)), declared.Name, signature),
                    implementation.Body);
        }

        // A shape reads only the declared types of fields.
        foreach (var field in type.Fields)
            if (field.Signature is { } fieldSignature)
                field.Signature = new FieldSignature(Type(fieldSignature.FieldType));

        foreach (var method in type.Methods)
        {
            if (method.Signature is not { } signature) continue;

            // A generic method of the class keeps its own type parameters.
            var returnType = Type(signature.ReturnType);
            TypeSignature[] parameterTypes = [.. signature.ParameterTypes.Select(Type)];

            method.Signature = new MethodSignature(signature.Attributes, returnType, parameterTypes)
            {
                GenericParameterCount = signature.GenericParameterCount
            };
            method.Parameters.PullUpdatesFromMethodSignature();
        }
    }

    private void RetypeBody(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return;

        foreach (var local in body.LocalVariables)
            local.VariableType = Type(local.VariableType);

        foreach (var instruction in body.Instructions)
            instruction.Operand = Rebind(instruction.Operand) ?? GenericOperands.Retype(instruction.Operand, Type);
    }

    private TypeSignature Type(TypeSignature type)
    {
        return Mapped(type.InstantiateGenericTypes(_instantiation.Context));
    }

    private TypeSignature Mapped(TypeSignature type)
    {
        return type switch
        {
            GenericInstanceTypeSignature generic when Own(generic) is { } clone =>
                clone.ToTypeSignature(clone.IsValueType),
            GenericInstanceTypeSignature generic => new GenericInstanceTypeSignature(
                generic.GenericType, generic.IsValueType, [.. generic.TypeArguments.Select(Mapped)]),
            TypeDefOrRefSignature { Type: var named } when Clone(named) is { } clone =>
                clone.ToTypeSignature(clone.IsValueType),
            SzArrayTypeSignature array => new SzArrayTypeSignature(Mapped(array.BaseType)),
            ByReferenceTypeSignature reference => new ByReferenceTypeSignature(Mapped(reference.BaseType)),
            PointerTypeSignature pointer => new PointerTypeSignature(Mapped(pointer.BaseType)),
            _ => type
        };
    }

    private TypeDefinition? Clone(ITypeDefOrRef? type)
    {
        return type is TypeDefinition definition && _clones.TryGetValue(definition, out var clone) ? clone : null;
    }

    private IMetadataMember? Rebind(object? operand)
    {
        return operand switch
        {
            TypeDefinition type => Clone(type),
            MemberReference { IsField: true } field => FieldOf(field),
            FieldDefinition field => FieldOf(field),
            MethodSpecification => null,
            IMethodDescriptor method => MethodOf(method),
            _ => null
        };
    }

    private FieldDefinition? FieldOf(IFieldDescriptor field)
    {
        return Owner(field.DeclaringType)?.Fields.FirstOrDefault(candidate => candidate.Name == field.Name);
    }

    // Overloads are told apart by their parameters after instantiation.
    private MethodDefinition? MethodOf(IMethodDescriptor method)
    {
        if (Owner(method.DeclaringType) is not { } owner || method.Signature is not { } wanted) return null;

        TypeSignature[] parameters = [.. wanted.ParameterTypes.Select(Type)];

        return owner.Methods.FirstOrDefault(candidate =>
            candidate.Name == method.Name
            && candidate.Signature is { } signature
            && signature.HasThis == wanted.HasThis
            && signature.ParameterTypes.SequenceEqual(parameters, SignatureComparer.Default));
    }

    private TypeDefinition? Owner(ITypeDescriptor? declaring)
    {
        if (declaring is TypeDefinition definition) return Clone(definition);

        return declaring is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
               && generic.InstantiateGenericTypes(_instantiation.Context) is GenericInstanceTypeSignature instantiated
            ? Own(instantiated)
            : null;
    }

    // A family type maps to this clone only over this instantiation's arguments. The class may refer to another
    // instantiation of itself.
    private TypeDefinition? Own(GenericInstanceTypeSignature generic)
    {
        return Clone(generic.GenericType) is { } clone
               && generic.TypeArguments.SequenceEqual(_instantiation.TypeArgs, SignatureComparer.Default)
            ? clone
            : null;
    }
}
