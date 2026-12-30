using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>Finds the module methods that a call may run or the host may call.</summary>
internal sealed class OwnDispatch
{
    private static readonly HashSet<string> ObjectMembers = new(StringComparer.Ordinal)
    {
        "ToString", "Equals", "GetHashCode", "Finalize"
    };

    private readonly ModuleDefinition _module;
    private readonly Dictionary<(string Name, int Count), List<MethodDefinition>> _byShape = [];
    private readonly Dictionary<MethodDefinition, List<MethodDefinition>> _explicit = [];

    public OwnDispatch(ModuleDefinition module)
    {
        _module = module;
        foreach (var type in module.GetAllTypes())
        {
            foreach (var method in type.Methods.Where(method => method.IsVirtual))
                Listed(_byShape, (method.Name?.ToString() ?? string.Empty, method.Parameters.Count)).Add(method);

            foreach (var implemented in type.MethodImplementations)
                if (Own(implemented.Declaration) is { } declared && implemented.Body is MethodDefinition body)
                    Listed(_explicit, declared).Add(body);
        }
    }

    /// <summary>
    ///     Returns the module methods a call may run. A virtual call includes every module method with the same name
    ///     and arity and every explicit implementation.
    /// </summary>
    public IReadOnlyList<MethodDefinition> Targets(CilInstruction call)
    {
        if (Own(call.Operand) is not { } named) return [];
        if (call.OpCode.Code is not (CilCode.Callvirt or CilCode.Ldvirtftn) || !named.IsVirtual) return [named];

        HashSet<MethodDefinition> targets = [named];
        targets.UnionWith(_byShape.GetValueOrDefault((named.Name?.ToString() ?? string.Empty, named.Parameters.Count))
                          ?? []);
        targets.UnionWith(_explicit.GetValueOrDefault(named) ?? []);

        return [.. targets];
    }

    /// <summary>
    ///     Returns the module methods the host may call with values of its own. These are the entry point,
    ///     address-taken methods, methods the framework may dispatch to and a library's surface.
    /// </summary>
    public HashSet<MethodDefinition> Entered()
    {
        HashSet<MethodDefinition> entered = [];
        if (_module.ManagedEntryPoint is MethodDefinition entry) entered.Add(entry);

        var library = _module.ManagedEntryPoint is null;
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.IsVirtual && (ObjectMembers.Contains(method.Name?.ToString() ?? string.Empty)
                                     || ReachesFramework(type)))
                entered.Add(method);
            if (library && method.IsPublic && Visible(type)) entered.Add(method);
        }

        entered.UnionWith(AddressesTaken());
        return entered;
    }

    private IEnumerable<MethodDefinition> AddressesTaken()
    {
        return _module.GetAllTypes()
            .SelectMany(type => type.Methods)
            .SelectMany(method => method.CilMethodBody?.Instructions.AsEnumerable() ?? [])
            .Where(instruction => instruction.OpCode.Code is CilCode.Ldftn or CilCode.Ldvirtftn)
            .SelectMany(Targets);
    }

    private MethodDefinition? Own(object? operand)
    {
        return OwnDefinitions.FindMethod(operand) is { } method && method.DeclaringModule == _module ? method : null;
    }

    // The framework can call slots of a type that implements one of its interfaces or derives from one of its classes
    // other than the root ones.
    private bool ReachesFramework(TypeDefinition type)
    {
        for (TypeDefinition? at = type; at is not null; at = OwnType(at.BaseType))
        {
            if (at.Interfaces.Any(one => OwnType(one.Interface) is null)) return true;
            if (at.BaseType is { } baseType && OwnType(baseType) is null
                                            && baseType.FullName is not ("System.Object" or "System.ValueType"))
                return true;
        }

        return false;
    }

    private TypeDefinition? OwnType(ITypeDefOrRef? type)
    {
        return OwnDefinitions.FindType(type) is { } own && own.DeclaringModule == _module ? own : null;
    }

    private static bool Visible(TypeDefinition type)
    {
        for (TypeDefinition? at = type; at is not null; at = at.DeclaringType)
            if (!(at.IsPublic || at.IsNestedPublic)) return false;

        return true;
    }

    private static List<TValue> Listed<TKey, TValue>(Dictionary<TKey, List<TValue>> lists, TKey key)
        where TKey : notnull
    {
        if (lists.TryGetValue(key, out var list)) return list;

        list = [];
        lists[key] = list;
        return list;
    }
}
