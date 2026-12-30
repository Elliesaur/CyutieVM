using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeShapingPipeline
{
    private readonly int _lastRepeatable;
    private readonly IReadOnlyList<(IProtection Protection, int Times)> _ordered;
    private readonly IReadOnlyList<IReadOnlyDictionary<string, int>> _aimed;
    private readonly int _rounds;

    public RuntimeShapingPipeline(IReadOnlyList<IProtection> registry, ProtectionPlan plan)
    {
        // Only the stages of this phase are ordered. The plan may name stages with nothing to run on this copy.
        var own = registry.ToDictionary(protection => protection.Name, StringComparer.Ordinal);
        _ordered =
        [
            .. ProtectionOrder.Of(ProtectionRegistry.Describe(), plan)
                .Where(entry => entry.Protection.Phase == ProtectionPhase.Runtime)
                .Select(entry => (own[entry.Protection.Name], entry.Times))
        ];
        _aimed = [.. _ordered.Select(entry => ProtectionOrder.StagesAimed(entry.Protection, plan))];
        _rounds = plan.Rounds < 1 ? 1 : plan.Rounds;
        _lastRepeatable = LastRepeatable(_ordered);
    }

    public IReadOnlyList<IProtection> Protections => [.. _ordered.Select(entry => entry.Protection)];

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        var writtenTo = EngineInstruments.ShapingFile;
        List<string>? ran = writtenTo is null ? null : [];

        for (var round = 0; round < _rounds; round++)
            for (var at = 0; at <= _lastRepeatable; at++)
            {
                if (round > 0 && !_ordered[at].Protection.Repeatable) continue;

                injected = Apply(_ordered[at], _aimed[at], injected, shaping, ran);
            }

        for (var at = _lastRepeatable + 1; at < _ordered.Count; at++)
            injected = Apply(_ordered[at], _aimed[at], injected, shaping, ran);

        if (writtenTo is { } file && ran is { } lines) File.AppendAllLines(file, lines);

        return injected;
    }

    private static IReadOnlyList<TypeDefinition> Apply(
        (IProtection Protection, int Times) entry,
        IReadOnlyDictionary<string, int> aimed,
        IReadOnlyList<TypeDefinition> injected,
        RuntimeShaping shaping,
        List<string>? ran)
    {
        for (var time = 0; time < entry.Times; time++)
            foreach (var stage in entry.Protection.Stages)
                for (var again = aimed.GetValueOrDefault(stage.Name, 1); again > 0; again--)
                {
                    ran?.Add($"{entry.Protection.Name}\t{stage.Name}");
                    injected = stage.Run(injected, shaping);
                }

        return injected;
    }

    private static int LastRepeatable(IReadOnlyList<(IProtection Protection, int Times)> ordered)
    {
        for (var at = ordered.Count - 1; at >= 0; at--)
            if (ordered[at].Protection.Repeatable)
                return at;

        return -1;
    }
}
