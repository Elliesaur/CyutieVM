using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Replaces calls of generic methods over concrete arguments with calls of concrete copies.</summary>
internal sealed class GenericMethodInstantiations
{
    // A method that instantiates itself with ever larger arguments would never stop. Calls past this bound keep the
    // open method and the lowering refuses them.
    private const int MostSpecialized = 256;

    private readonly ModuleDefinition _module;
    private readonly Dictionary<string, MethodDefinition> _methods = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeDefinition> _types = new(StringComparer.Ordinal);
    private readonly HashSet<MethodDefinition> _openMethods = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeDefinition> _openTypes = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<MethodDefinition> _pending = new();

    private GenericMethodInstantiations(ModuleDefinition module)
    {
        _module = module;
    }

    /// <summary>
    ///     Specializes the module's generic methods and removes unused open definitions that a library does not
    ///     publish.
    /// </summary>
    public static void Run(ModuleDefinition module, bool isLibrary)
    {
        var rewrite = new GenericMethodInstantiations(module);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods).ToList())
            rewrite._pending.Enqueue(method);

        while (rewrite._pending.TryDequeue(out var method))
            rewrite.Retarget(method);

        rewrite.DropUnreached(isLibrary);
    }

    private void Retarget(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return;

        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operand is MethodSpecification { Method: MethodDefinition open, Signature: { } instance }
                && Specialized(open, instance.TypeArguments) is { } concrete)
            {
                instruction.Operand = concrete;
            }
            else if (WrittenMember(instruction.Operand) is { } member)
            {
                instruction.Operand = member;
            }
        }
    }

    private MethodDefinition? Specialized(MethodDefinition open, IList<TypeSignature> arguments)
    {
        if (open.IsVirtual || open.CilMethodBody is null
                           || open.DeclaringType is not { GenericParameters.Count: 0 } owner
                           || !ReferenceEquals(open.DeclaringModule, _module)
                           || arguments.Any(argument => argument.NamesGenericParameter()))
            return null;

        var key = Key(open, arguments);
        if (_methods.TryGetValue(key, out var known)) return known;
        if (_methods.Count >= MostSpecialized) return null;

        var concrete = GenericMethodSpecializer.Specialize(new Instantiation(open, [.. arguments]));
        owner.Methods.Add(concrete);
        _openMethods.Add(open);
        _methods[key] = concrete;
        _pending.Enqueue(concrete);

        return concrete;
    }

    // The compiler's lambda, closure and iterator types are specialized with the method.
    private IMemberDescriptor? WrittenMember(object? operand)
    {
        if (operand is not MemberReference
            {
                Parent: TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            } member)
            return null;

        if (instance.GenericType is not TypeDefinition open || !IsWritten(open)) return null;
        if (instance.TypeArguments.Any(argument => argument.NamesGenericParameter())) return null;
        if (SpecializedType(open, instance.TypeArguments) is not { } concrete) return null;

        var context = GenericContext.FromType(instance);

        return member.Signature switch
        {
            FieldSignature => concrete.Fields.FirstOrDefault(field => field.Name == member.Name),
            MethodSignature signature => concrete.Methods.SingleOrDefault(method =>
                method.Name == member.Name && Matches(method.Signature, signature.InstantiateGenericTypes(context))),
            _ => null
        };
    }

    private TypeDefinition? SpecializedType(TypeDefinition open, IList<TypeSignature> arguments)
    {
        var key = Key(open, arguments);
        if (_types.TryGetValue(key, out var known)) return known;
        if (_types.Count >= MostSpecialized || open.DeclaringType is not { } owner) return null;

        // Nesting in the same owner keeps access to its private members.
        var concrete = GenericTypeSpecializer.Specialize(new Instantiation(open, [.. arguments]));
        concrete.Name = $"{WithoutArity(open.Name?.ToString() ?? "Type")}_{_types.Count}";
        owner.NestedTypes.Add(concrete);
        _types[key] = concrete;
        _openTypes.Add(open);
        foreach (var method in SelfAndNested(concrete).SelectMany(type => type.Methods))
            _pending.Enqueue(method);

        return concrete;
    }

    // Reachability starts outside open definitions to remove groups that only name each other.
    private void DropUnreached(bool isLibrary)
    {
        // An unused open type is removed because its initializer would still run. A library keeps its published types.
        HashSet<TypeDefinition> openTypes = new(
            _module.GetAllTypes().Where(type =>
                _openTypes.Contains(type) || IsWrittenForMethod(type) || IsRetiredGeneric(type, isLibrary)),
            ReferenceEqualityComparer.Instance);
        var reachability = new Reachability(method => IsDroppable(method, isLibrary));
        reachability.Walk(_module.GetAllTypes().Where(type => !openTypes.Any(open => IsWithin(type, open))));

        foreach (var method in _module.GetAllTypes().SelectMany(type => type.Methods).ToList())
            if (IsDroppable(method, isLibrary) && !reachability.Reaches(method))
                method.DeclaringType!.Methods.Remove(method);

        foreach (var type in openTypes.Where(type => !reachability.Reaches(type)))
            if (type.DeclaringType is { } outer) outer.NestedTypes.Remove(type);
            else _module.TopLevelTypes.Remove(type);
    }

    private bool IsDroppable(MethodDefinition method, bool isLibrary)
    {
        var generic = _openMethods.Contains(method) || method is { GenericParameters.Count: > 0, IsVirtual: false };
        var published = isLibrary && method.IsPublic && method.DeclaringType!.IsPublic;

        return generic && !published;
    }

    private bool IsRetiredGeneric(TypeDefinition type, bool isLibrary)
    {
        return ReferenceEquals(type.DeclaringModule, _module)
               && type.GenericParameters.Count > 0
               && !(isLibrary && (type.IsPublic || type.IsNestedPublic));
    }

    private static IEnumerable<TypeSignature> Declared(TypeDefinition type)
    {
        if (type.BaseType?.ToTypeSignature(false) is { } baseType) yield return baseType;

        foreach (var implemented in type.Interfaces)
            if (implemented.Interface?.ToTypeSignature(false) is { } contract)
                yield return contract;

        foreach (var field in type.Fields)
            if (field.Signature is { FieldType: var held })
                yield return held;
    }

    private static IEnumerable<TypeSignature> Signed(MethodDefinition method)
    {
        if (method.Signature is { } signature)
            foreach (var part in signature.ParameterTypes.Prepend(signature.ReturnType))
                yield return part;

        if (method.CilMethodBody is { } body)
            foreach (var local in body.LocalVariables)
                yield return local.VariableType;
    }

    private static MethodDefinition? Called(object? operand)
    {
        return operand switch
        {
            MethodDefinition definition => definition,
            MethodSpecification { Method: MethodDefinition definition } => definition,
            _ => null
        };
    }

    private static IEnumerable<TypeDefinition> Mentioned(TypeSignature signature)
    {
        switch (signature)
        {
            case TypeDefOrRefSignature { Type: TypeDefinition defined }:
                yield return defined;
                break;
            case GenericInstanceTypeSignature generic:
                if (generic.GenericType is TypeDefinition open) yield return open;
                foreach (var argument in generic.TypeArguments)
                foreach (var inner in Mentioned(argument))
                    yield return inner;
                break;
            case TypeSpecificationSignature wrapper:
                foreach (var inner in Mentioned(wrapper.BaseType))
                    yield return inner;
                break;
        }
    }

    private static TypeDefinition? NamedType(object? operand)
    {
        var owner = operand switch
        {
            MethodSpecification { Method: { } method } => method.DeclaringType,
            ITypeDescriptor type => type,
            IMemberDescriptor member => member.DeclaringType,
            _ => null
        };

        return owner switch
        {
            TypeDefinition defined => defined,
            TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition generic } } =>
                generic,
            _ => null
        };
    }

    private static bool IsWithin(TypeDefinition type, TypeDefinition outer)
    {
        for (var level = type; level is not null; level = level.DeclaringType)
            if (ReferenceEquals(level, outer))
                return true;

        return false;
    }

    private bool IsWrittenForMethod(TypeDefinition type)
    {
        return IsWritten(type) && type.DeclaringType!.GenericParameters.Count == 0;
    }

    // The compiler's nested types for a generic method redeclare its parameters.
    private bool IsWritten(TypeDefinition type)
    {
        return ReferenceEquals(type.DeclaringModule, _module)
               && type.DeclaringType is not null
               && type.GenericParameters.Count > 0
               && type.Name?.ToString() is ['<', ..];
    }

    private static string WithoutArity(string name)
    {
        var tick = name.IndexOf('`');

        return tick < 0 ? name : name[..tick];
    }

    private static bool Matches(MethodSignature? actual, MethodSignature wanted)
    {
        return actual is not null
               && actual.HasThis == wanted.HasThis
               && actual.ParameterTypes.SequenceEqual(wanted.ParameterTypes, SignatureComparer.Default);
    }

    private static IEnumerable<TypeDefinition> SelfAndNested(TypeDefinition root)
    {
        yield return root;

        foreach (var nested in root.NestedTypes)
        foreach (var inner in SelfAndNested(nested))
            yield return inner;
    }

    private static string Key(IMemberDescriptor open, IEnumerable<TypeSignature> arguments)
    {
        return $"{open.FullName}<{string.Join(',', arguments.Select(argument => argument.FullName))}>";
    }

    private sealed class Reachability
    {
        private readonly Func<MethodDefinition, bool> _droppable;
        private readonly HashSet<TypeDefinition> _types = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<MethodDefinition> _methods = new(ReferenceEqualityComparer.Instance);
        private readonly Queue<MethodDefinition> _pending = new();

        public Reachability(Func<MethodDefinition, bool> droppable)
        {
            _droppable = droppable;
        }

        public bool Reaches(TypeDefinition type)
        {
            return _types.Contains(type);
        }

        public bool Reaches(MethodDefinition method)
        {
            return _methods.Contains(method);
        }

        public void Walk(IEnumerable<TypeDefinition> roots)
        {
            foreach (var type in roots) ReachType(type);

            while (_pending.TryDequeue(out var method))
            {
                var owner = method.DeclaringType!;
                foreach (var shown in Signed(method))
                foreach (var mentioned in Mentioned(shown))
                    Name(owner, mentioned);

                if (method.CilMethodBody is not { } body) continue;

                foreach (var instruction in body.Instructions)
                {
                    if (Called(instruction.Operand) is { } called && !ReferenceEquals(called, method))
                        ReachMethod(called);
                    Name(owner, NamedType(instruction.Operand));
                }
            }
        }

        private void ReachMethod(MethodDefinition method)
        {
            if (_methods.Add(method)) _pending.Enqueue(method);
        }

        private void ReachType(TypeDefinition type)
        {
            if (!_types.Add(type)) return;

            foreach (var method in type.Methods)
                if (!_droppable(method))
                    ReachMethod(method);

            foreach (var shown in Declared(type))
            foreach (var mentioned in Mentioned(shown))
                Name(type, mentioned);
        }

        // A type does not keep itself or its outer types alive.
        private void Name(TypeDefinition from, TypeDefinition? type)
        {
            for (var outer = type; outer is not null; outer = outer.DeclaringType)
                if (!IsWithin(from, outer))
                    ReachType(outer);
        }
    }
}
