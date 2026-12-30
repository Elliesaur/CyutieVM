using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Decides which element types the engine owns.</summary>
internal sealed class OwnedElements
{
    private readonly ModuleDefinition _module;

    // The value tuple instantiations passed to the framework.
    private readonly IReadOnlySet<string> _crossingTuples;

    // The open names of the delegate types the module makes.
    private readonly HashSet<string> _delegates;

    private readonly HashSet<TypeDefinition> _groupings = new(ReferenceEqualityComparer.Instance);

    public OwnedElements(ModuleDefinition module, IReadOnlySet<string> crossingTuples)
    {
        _module = module;
        _crossingTuples = crossingTuples;
        _delegates = [.. DelegatesMadeIn(module)];
    }

    public bool IsStruct(TypeSignature element)
    {
        return element switch
        {
            TypeDefOrRefSignature { Type: TypeDefinition { IsValueType: true, IsEnum: false } definition } =>
                ReferenceEquals(definition.DeclaringModule, _module),
            GenericInstanceTypeSignature { GenericType: TypeDefinition { IsValueType: true, IsEnum: false } generic } =>
                ReferenceEquals(generic.DeclaringModule, _module),
            _ => false
        };
    }

    /// <summary>
    ///     Determines whether a type is a class of the module or an interface only its classes implement.
    /// </summary>
    public bool IsClass(TypeSignature element)
    {
        return element is TypeDefOrRefSignature { Type: TypeDefinition definition }
               && ReferenceEquals(definition.DeclaringModule, _module)
               && TypeHierarchy.HoldsOnlyObjects(definition);
    }

    public bool IsDelegate(TypeSignature element)
    {
        return _delegates.Count > 0
               && OpenName(element.GetUnderlyingTypeDefOrRef()) is { } open
               && _delegates.Contains(open)
               && PassedDelegates.IsDelegate(element);
    }

    public void AddGrouping(TypeDefinition grouping)
    {
        _groupings.Add(grouping);
    }

    public bool IsGrouping(TypeSignature element)
    {
        return element is TypeDefOrRefSignature { Type: TypeDefinition definition } && _groupings.Contains(definition);
    }

    /// <summary>Returns why the host cannot hold a type or null if it can.</summary>
    public ElementKind? KindOf(TypeSignature element)
    {
        // Delegate types and groupings are also program classes and must be checked first.
        if (IsStruct(element)) return ElementKind.Struct;
        if (IsOwnedTuple(element)) return ElementKind.OwnedTuple;
        if (IsDelegate(element)) return ElementKind.Delegate;
        if (IsGrouping(element)) return ElementKind.Grouping;
        if (element is SzArrayTypeSignature) return ElementKind.Array;
        if (IsClass(element)) return ElementKind.Class;

        return null;
    }

    public bool Places(TypeSignature element, ElementRole role)
    {
        return KindOf(element) is { } kind && Takes(role, kind);
    }

    private static bool Takes(ElementRole role, ElementKind kind)
    {
        return role switch
        {
            ElementRole.Comparer or ElementRole.Contract => kind is ElementKind.Struct or ElementKind.OwnedTuple
                or ElementKind.Grouping or ElementKind.Class,
            ElementRole.Sequence => kind is ElementKind.Struct or ElementKind.OwnedTuple or ElementKind.Grouping
                or ElementKind.Delegate or ElementKind.Class,
            ElementRole.Collection => kind is ElementKind.Struct or ElementKind.Delegate or ElementKind.Grouping
                or ElementKind.Array or ElementKind.Class,
            ElementRole.QueryResult => kind is ElementKind.Struct or ElementKind.Class,
            ElementRole.ArrayMembers => kind is not ElementKind.OwnedTuple,
            ElementRole.View => true,
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, null)
        };
    }

    private bool IsOwnedTuple(TypeSignature element)
    {
        return FrameworkTuples.IsTuple(element) && element.FullName is { } name && !_crossingTuples.Contains(name);
    }

    private static IEnumerable<string> DelegatesMadeIn(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor made }
                    && DelegateShape.IsDelegateConstructor(made)
                    && OpenName(made.DeclaringType) is { } open)
                    yield return open;
        }
    }

    private static string? OpenName(ITypeDescriptor? type)
    {
        return type is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? instance.GenericType.FullName
            : type?.FullName;
    }
}
