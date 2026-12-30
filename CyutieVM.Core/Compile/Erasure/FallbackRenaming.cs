using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Fallbacks;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>Renames the methods that could not be virtualized and remembers their old names.</summary>
internal sealed class FallbackRenaming
{
    private readonly Dictionary<MethodDefinition, string> _namesBefore = new(ReferenceEqualityComparer.Instance);

    public FallbackRenaming(
        IReadOnlyList<MethodDefinition> fallbacks,
        IReadOnlyDictionary<MethodDefinition, string>? reasons,
        IReadOnlySet<MethodDefinition>? preserved,
        IReadOnlyList<string>? names = null)
    {
        List<FallbackMethod> renamed = [];
        for (var at = 0; at < fallbacks.Count; at++)
        {
            var method = fallbacks[at];
            string original = method.Name!;
            _namesBefore[method] = original;

            // Outside code or the loader binds to these by name. A new name is chosen by position because callers
            // supply one per fallback in order.
            var bound = preserved?.Contains(method) == true
                        || method.IsVirtual
                        || method.IsRuntimeSpecialName;
            var opaque = bound
                ? original
                : names is not null && at < names.Count
                    ? names[at]
                    : $"kept_{at}";
            method.Name = opaque;
            var reason = reasons is not null && reasons.TryGetValue(method, out var recorded)
                ? recorded
                : "the method was not virtualized";
            renamed.Add(new FallbackMethod(original, opaque, method, reason));
        }

        RenamedMethods = renamed;
    }

    /// <summary>Gets one entry per fallback in the given order.</summary>
    public IReadOnlyList<FallbackMethod> RenamedMethods { get; }

    public string? NameBefore(MethodDefinition method)
    {
        return _namesBefore.TryGetValue(method, out var original) ? original : method.Name?.ToString();
    }
}
