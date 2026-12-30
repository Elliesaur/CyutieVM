using AsmResolver.DotNet;
using CyutieVM.Core.Select.Instructions;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>The latest compile of each method and everything it read.</summary>
internal sealed class CompileMemory
{
    private readonly Dictionary<MethodDefinition, CompileEntry> _compiles = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    ///     Gets whether every reused compile is also compiled again and compared.
    /// </summary>
    public static bool CheckEnabled { get; } = Environment.GetEnvironmentVariable("CYUTIEVM_COMPILE_CHECKED") == "1";

    public void Remember(MethodDefinition method, string identity, PassSources sources, MethodRun run, GeneratedCode code)
    {
        if (run.Reads is null) return;

        run.Reads.Close();
        _compiles[method] = new CompileEntry(identity, sources.Print, sources.SharedObjects, run, code);
    }

    public (MethodRun Run, GeneratedCode Code)? Recall(MethodDefinition? method, string identity, PassSources sources)
    {
        if (method is null || !_compiles.TryGetValue(method, out var remembered)) return null;
        if (!string.Equals(remembered.Identity, identity, StringComparison.Ordinal)) return null;
        if (!string.Equals(remembered.Print, sources.Print, StringComparison.Ordinal)) return null;
        if (remembered.Shared.Count != sources.SharedObjects.Count) return null;
        for (var at = 0; at < sources.SharedObjects.Count; at++)
            if (!ReferenceEquals(remembered.Shared[at], sources.SharedObjects[at]))
                return null;

        if (!remembered.Run.Reads!.Matches(sources)) return null;

        return (remembered.Run, remembered.Code);
    }

    private sealed record CompileEntry(
        string Identity, string Print, IReadOnlyList<object> Shared, MethodRun Run, GeneratedCode Code);
}
