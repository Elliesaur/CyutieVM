using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Metadata;

/// <summary>A program and the non-framework libraries it refers to.</summary>
internal sealed class ReferencedLibraries
{
    private static readonly char[] PathLetters = ['/', '\\', ':'];

    private readonly List<ModuleDefinition> _modules = [];

    private ReferencedLibraries()
    {
    }

    public IReadOnlyList<ModuleDefinition> Modules => _modules;

    public bool IsComplete { get; private set; } = true;

    /// <summary>Finds the libraries of a program. Names that contain a path are refused.</summary>
    public static ReferencedLibraries Of(ModuleDefinition program)
    {
        RefusePaths(program);
        LeaveOutOtherMachines(program);
        var core = program.AssemblyReferences.FirstOrDefault(
            reference => reference.Name?.ToString() is "System.Runtime" or "System.Private.CoreLib" or "netstandard");
        var frameworks = Above(FolderOf(program, core, out _));

        ReferencedLibraries libraries = new();
        libraries._modules.Add(program);
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (var at = 0; at < libraries._modules.Count; at++)
            foreach (var reference in libraries._modules[at].AssemblyReferences)
            {
                if (reference.Name?.ToString() is not { Length: > 0 } name || !seen.Add(name)) continue;

                if (FolderOf(libraries._modules[at], reference, out var found) is not { } folder)
                {
                    libraries.IsComplete = false;

                    continue;
                }

                // The frameworks all lie beside the main one. A package may be found outside its shipped folder and
                // counts as a library anywhere.
                if (Above(folder) == frameworks) continue;

                RefusePaths(found!);
                libraries._modules.Add(found!);
            }

        return libraries;
    }

    private static void RefusePaths(ModuleDefinition module)
    {
        var names = module.AssemblyReferences.SelectMany(reference => new[] { reference.Name, reference.Culture })
            .Concat(module.FileReferences.Select(file => file.Name));
        foreach (var name in names)
            if (name?.ToString() is { } text && (text == ".." || text.IndexOfAny(PathLetters) >= 0))
                throw new NotSupportedException(
                    $"'{module.Name}' refers to a file by the path '{text}'. Name the library without a path because "
                    + "following this one would open a file outside the folder of the program.");
    }

    // The settings beside a program can add search folders. Windows logs in to another machine by itself when a folder
    // on it is opened.
    private static void LeaveOutOtherMachines(ModuleDefinition program)
    {
        if (program.RuntimeContext?.AssemblyResolver is not AssemblyResolverBase { SearchDirectories: var folders })
            return;

        foreach (var folder in folders.Where(folder => folder.StartsWith(@"\\") || folder.StartsWith("//")).ToList())
            folders.Remove(folder);
    }

    // All framework libraries lie two folders up in their version folders.
    private static string? Above(string? folder)
    {
        return Path.GetDirectoryName(Path.GetDirectoryName(folder));
    }

    private static string? FolderOf(ModuleDefinition module, AssemblyReference? reference, out ModuleDefinition? found)
    {
        AssemblyDefinition? assembly = null;
        reference?.Resolve(module.RuntimeContext, out assembly);
        found = assembly?.ManifestModule;

        return found?.FilePath is { Length: > 0 } path ? Path.GetDirectoryName(Path.GetFullPath(path)) : null;
    }
}
