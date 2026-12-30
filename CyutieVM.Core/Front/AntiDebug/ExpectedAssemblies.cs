using AsmResolver.DotNet;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Lists the assemblies a clean run of a program may load beside those of the framework.</summary>
internal static class ExpectedAssemblies
{
    private static readonly string[] Loaders =
    [
        "Load", "LoadFrom", "LoadFile", "UnsafeLoadFrom", "LoadWithPartialName", "LoadFromAssemblyName",
        "LoadFromAssemblyPath", "LoadFromStream", "CreateInstanceFrom", "CreateInstanceFromAndUnwrap"
    ];

    private static readonly string[] LoadingTypes = ["Assembly", "AssemblyLoadContext", "Activator", "AppDomain"];

    /// <summary>Returns the simple names. It is <c>null</c> when they cannot be known in advance.</summary>
    public static IReadOnlyList<string>? Of(ModuleDefinition module)
    {
        if (module.ManagedEntryPointMethod is null) return null;

        var libraries = ReferencedLibraries.Of(module);
        if (!libraries.IsComplete || libraries.Modules.Any(LoadsAssemblies)) return null;

        return [.. libraries.Modules.Select(one => one.Assembly?.Name?.ToString() ?? string.Empty)];
    }

    private static bool LoadsAssemblies(ModuleDefinition module)
    {
        return module.GetImportedMemberReferences().Any(member =>
            Loaders.Contains(member.Name?.ToString()) && LoadingTypes.Contains(member.DeclaringType?.Name?.ToString()));
    }
}
