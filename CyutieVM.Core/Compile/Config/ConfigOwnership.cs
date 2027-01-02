namespace CyutieVM.Core.Compile.Config;

/// <summary>Classifies each command line flag by whether it may be passed with a config document.</summary>
internal static class ConfigOwnership
{
    private static readonly Dictionary<string, string> DocumentOptions = new(StringComparer.Ordinal)
    {
        ["--instruction-set"] = "engine.instruction-set",
        ["--nesting"] = "engine.nesting",
        ["--variant"] = "engine.variant",
        ["--metamorphic"] = "engine.metamorphic",
        ["--traceable-names"] = "engine.names",
        ["--art"] = "engine.names",
        ["--mislead"] = "engine.names",
        ["--instrumentation"] = "engine.instrumentation",
        ["--fusion-positions"] = "engine.fusion-positions",
        ["--withhold"] = "engine.opcode-set.withheld",
        ["--protections"] = "protections.plan",
        ["--without"] = "protections.without",
        ["--rounds"] = "protections.rounds",
        ["--disperse"] = "protections.disperse",
        ["--opaque-edges"] = "protections.opaque-edges",
        ["--round-trip-passes"] = "protections.round-trip-passes",
        ["--no-harden"] = "protections.hardening.enabled",
        ["--hardening-budget"] = "protections.hardening.budget",
        ["--mba-budget"] = "protections.hardening.mba",
        ["--constant-budget"] = "protections.hardening.constants",
        ["--hashed-equality-budget"] = "protections.hardening.hashed-equality",
        ["--depth"] = "depth.depth",
        ["--deepen"] = "depth.placed",
        ["--offload"] = "depth.offload",
        ["--offload-level"] = "depth.offload-level",
        ["--level-bodies"] = "depth.level-bodies",
        ["--level-opcodes"] = "depth.level-opcodes",
        ["--methods"] = "selection.methods",
        ["--types"] = "selection.types",
        ["--secret-guard"] = "secret.guards",
        ["--secret-unlock"] = "secret.unlocks",
        ["--secret-rounds"] = "secret.rounds",
        ["--compile-threads"] = "compile.threads",
        ["--anti-debug"] = "anti-debug.level",
        ["--anti-debug-readers"] = "anti-debug.readers",
        ["--anti-debug-keyed"] = "anti-debug.keyed",
        ["--parser-tricks"] = "parser-tricks.use",

        // Pinning changes the artifact and removes its diversity. Such a build should not be shipped.
        ["--pin-routine"] = "nothing: a pinned routine removes the diversity a licensee is paying for"
    };

    private static readonly Dictionary<string, string> ForbiddenOptions = new(StringComparer.Ordinal)
    {
        ["--reproducible"] = "a reproducible build takes the development schedule of committed constants and would "
                             + "replace this licensee's keys with ones anybody has"
    };

    /// <summary>Returns why a flag may not be passed beside a document. Returns <c>null</c> when it may.</summary>
    public static string? GetRefusalReason(string flag, string path)
    {
        if (ForbiddenOptions.TryGetValue(flag, out var reason))
            return $"{flag} is refused beside {path} because {reason}.";

        return DocumentOptions.TryGetValue(flag, out var key)
            ? $"{flag} is refused beside {path}. The document sets it in {key}."
            : null;
    }
}
