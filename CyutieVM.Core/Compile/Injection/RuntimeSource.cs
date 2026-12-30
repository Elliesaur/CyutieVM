using AsmResolver.DotNet;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Reads this compiler's runtime from its own assembly for a cloner to copy.</summary>
internal static class RuntimeSource
{
    /// <summary>The namespace that contains every injectable runtime type.</summary>
    public const string RuntimeNamespace = "CyutieVM.Core.Vm";

    private const string ValuesNamespace = "CyutieVM.Core.Values";

    private const string ConstantStorage = "<PrivateImplementationDetails>";

    private static readonly HashSet<string> ValueTypes = ["Value", "ValueTag", "FloatOp"];

    private static readonly HashSet<string> ReferenceOnly =
    [
        "BytecodeVerifier", "BlobDecoder"
    ];

    private static readonly HashSet<string> KeepOnly =
    [
        "Binding"
    ];

    public static ModuleDefinition OpenRuntimeAssembly()
    {
        var location = typeof(Port).Assembly.Location;
        if (string.IsNullOrEmpty(location))
            throw new NotSupportedException(
                "This compiler cannot inject the runtime a protected program needs because it cannot read its own "
                + "assembly from disk.");

        return ModuleDefinition.FromFile(location);
    }

    public static IReadOnlyList<TypeDefinition> InjectableTypes(ModuleDefinition runtime)
    {
        return [.. runtime.TopLevelTypes.Where(IsInjectable)];
    }

    public static IReadOnlyList<TypeDefinition> Keepable(ModuleDefinition runtime)
    {
        return [.. runtime.TopLevelTypes.Where(type => IsInjectable(type) || IsEngineOnly(type))];
    }

    public static bool IsCloned(TypeDefinition type)
    {
        var outermost = type;
        while (outermost.DeclaringType is { } declaring) outermost = declaring;

        return outermost.Namespace?.ToString() is { } declared
               && (declared == RuntimeNamespace
                   || declared.StartsWith(RuntimeNamespace + ".", StringComparison.Ordinal));
    }

    private static bool IsInjectable(TypeDefinition type)
    {
        if (type.Name?.ToString() == ConstantStorage) return true;

        if (type.Namespace?.ToString() is not { } declared) return false;

        if (declared == ValuesNamespace)
            return type.Name?.ToString() is { } name && ValueTypes.Contains(name);

        if (declared != RuntimeNamespace
            && !declared.StartsWith(RuntimeNamespace + ".", StringComparison.Ordinal))
            return false;

        return type.Name?.ToString() is not { } declaredName
               || (!ReferenceOnly.Contains(declaredName) && !KeepOnly.Contains(declaredName));
    }

    private static bool IsEngineOnly(TypeDefinition type)
    {
        return type.Namespace?.ToString() == RuntimeNamespace
               && type.Name?.ToString() is { } name
               && KeepOnly.Contains(name);
    }
}
