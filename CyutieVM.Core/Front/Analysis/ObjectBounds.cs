using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>Finds the kinds of object that each declared type allows.</summary>
internal sealed class ObjectBounds
{
    private readonly ModuleDefinition _module;

    // Framework classes that module classes derive from. A value of one of them may be a module object.
    private readonly HashSet<string> _ownBases = new(StringComparer.Ordinal);

    public ObjectBounds(ModuleDefinition module)
    {
        _module = module;
        foreach (var type in module.GetAllTypes())
            if (FrameworkBaseOf(type) is { } framework)
                AddChain(framework);
    }

    /// <summary>Returns the kinds a declared type allows. An unknown type allows every kind.</summary>
    public ObjectKinds Admitted(TypeSignature? type)
    {
        return type switch
        {
            null or GenericParameterSignature => ObjectKinds.All,
            ByReferenceTypeSignature or PointerTypeSignature or FunctionPointerTypeSignature => ObjectKinds.None,
            ArrayBaseTypeSignature => ObjectKinds.EngineArray | ObjectKinds.Host | Delegates(type),
            TypeSpecificationSignature wrapper => Admitted(wrapper.BaseType),
            { IsValueType: true } => ObjectKinds.None,
            _ => Reference(type)
        };
    }

    /// <summary>Determines whether an equality check on a value of the type may reach a delegate.</summary>
    public static bool MayHoldDelegate(TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => PassedDelegates.IsDelegate(generic)
                                                    || generic.TypeArguments.Any(MayHoldDelegate),
            TypeSpecificationSignature wrapper => MayHoldDelegate(wrapper.BaseType),
            _ => type.FullName is "System.Object" or "System.ValueType" or "System.Delegate"
                     or "System.MulticastDelegate" or "System.ICloneable"
                     or "System.Runtime.Serialization.ISerializable"
                 || PassedDelegates.IsDelegate(type)
        };
    }

    /// <summary>
    ///     Determines whether a type is or is built over a delegate type or a delegate base type. Unknown types count.
    /// </summary>
    public static bool MentionsDelegate(TypeSignature? type)
    {
        return type switch
        {
            null or GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => PassedDelegates.IsDelegate(generic)
                                                    || generic.TypeArguments.Any(MentionsDelegate),
            TypeSpecificationSignature wrapper => MentionsDelegate(wrapper.BaseType),
            _ => type.FullName is "System.Delegate" or "System.MulticastDelegate" || PassedDelegates.IsDelegate(type)
        };
    }

    private ObjectKinds Reference(TypeSignature type)
    {
        var delegates = Delegates(type);
        var name = type.GetUnderlyingTypeDefOrRef()?.FullName;
        if (name is "System.Object") return ObjectKinds.All;
        if (name is "System.String") return ObjectKinds.String;
        if (name is "System.ValueType" or "System.Enum") return ObjectKinds.Boxed | delegates;
        if (name is "System.Array") return ObjectKinds.EngineArray | ObjectKinds.Host | delegates;
        if (PassedDelegates.IsDelegate(type) || name is "System.Delegate" or "System.MulticastDelegate")
            return ObjectKinds.Delegate;

        // A struct behind an interface of the module is an object of the class that holds it.
        if (OwnDefinitions.FindType(type) is { } own && own.DeclaringModule == _module)
            return ObjectKinds.Own | delegates;

        if (type.GetUnderlyingTypeDefOrRef() is { } framework && IsInterface(framework))
            return (ObjectKinds.All & ~ObjectKinds.Delegate) | delegates;

        return ObjectKinds.Host | delegates | (name is not null && _ownBases.Contains(name) ? ObjectKinds.Own : 0);
    }

    private static ObjectKinds Delegates(TypeSignature type)
    {
        return MayHoldDelegate(type) ? ObjectKinds.Delegate : ObjectKinds.None;
    }

    // A type that cannot be resolved is treated as an interface because that allows more kinds.
    private static bool IsInterface(ITypeDefOrRef type)
    {
        return Resolved(type) is not { } definition || definition.IsInterface;
    }

    private ITypeDefOrRef? FrameworkBaseOf(TypeDefinition type)
    {
        var at = type.BaseType;
        while (OwnDefinitions.FindType(at) is { } own && own.DeclaringModule == _module) at = own.BaseType;

        return at;
    }

    private void AddChain(ITypeDefOrRef framework)
    {
        ITypeDefOrRef? at = framework;
        while (at is not null && _ownBases.Add(at.FullName)) at = Resolved(at)?.BaseType;
    }

    private static TypeDefinition? Resolved(ITypeDefOrRef type)
    {
        return type.ContextModule?.RuntimeContext is { } context && type.TryResolve(context, out var definition)
            ? definition
            : null;
    }
}
