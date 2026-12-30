using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Adds the methods the host runs in place of framework members the engine cannot call as written.</summary>
internal sealed class HostShims
{
    private const string HolderName = "HostShims";

    private readonly ModuleDefinition _module;
    private readonly Dictionary<MethodDefinition, string> _added = new(ReferenceEqualityComparer.Instance);
    private TypeDefinition? _holder;

    /// <summary>Creates the shims of one compile. A holder from an earlier compile is reused.</summary>
    public HostShims(ModuleDefinition module)
    {
        _module = module;
        _holder = FindHolder(module);
    }

    /// <summary>Gets the added methods with the reason the host runs each.</summary>
    public IReadOnlyDictionary<MethodDefinition, string> Added => _added;

    public static bool IsHolder(TypeDefinition type)
    {
        return type.DeclaringType is null && type.Namespace is null or { Length: 0 } && type.Name == HolderName;
    }

    /// <summary>Adds a method with an empty body for the caller to write.</summary>
    public MethodDefinition Add(string kind, MethodSignature signature, string reason)
    {
        _holder ??= AddHolder();

        return AddTo(_holder, kind, signature, reason);
    }

    /// <summary>
    ///     Adds an empty method to a class of the module for a shim that needs that class's access to protected
    ///     members.
    /// </summary>
    public MethodDefinition AddTo(TypeDefinition owner, string kind, MethodSignature signature, string reason)
    {
        var method = new MethodDefinition($"{kind}{owner.Methods.Count}",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, signature)
        {
            CilMethodBody = new CilMethodBody()
        };
        owner.Methods.Add(method);
        method.Parameters.PullUpdatesFromMethodSignature();
        _added[method] = reason;

        return method;
    }

    private static TypeDefinition? FindHolder(ModuleDefinition module)
    {
        return module.TopLevelTypes.FirstOrDefault(IsHolder);
    }

    private TypeDefinition AddHolder()
    {
        var holder = new TypeDefinition(null, HolderName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            _module.CorLibTypeFactory.Object.Type);
        _module.TopLevelTypes.Add(holder);

        return holder;
    }
}
