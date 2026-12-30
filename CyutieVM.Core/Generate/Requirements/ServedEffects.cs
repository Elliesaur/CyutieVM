using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Requirements;

internal static class ServedEffects
{
    private static readonly Dictionary<Requirement, MeaningEffect[]> Reached = new()
    {
        [Requirement.ExtentAndLifetime] = [MeaningEffect.Allocate, MeaningEffect.Release],
        [Requirement.Store] = [MeaningEffect.Read, MeaningEffect.Write],
        [Requirement.Control] = [MeaningEffect.Compare, MeaningEffect.Select],
        [Requirement.Activation] = [MeaningEffect.Invoke, MeaningEffect.Return],
        [Requirement.Boundary] = [MeaningEffect.Cross],
        [Requirement.Faults] =
            [MeaningEffect.Raise, MeaningEffect.Accept, MeaningEffect.Enter, MeaningEffect.Leave, MeaningEffect.Hold],
        [Requirement.Suspension] = [MeaningEffect.Suspend, MeaningEffect.Resume],
        [Requirement.Identity] = [MeaningEffect.Distinguish],
        [Requirement.Readiness] = [MeaningEffect.Ready]
    };

    public static IReadOnlyList<MeaningEffect> Of(Requirement requirement)
    {
        return Reached.TryGetValue(requirement, out var reached) ? reached : [];
    }

    public static IReadOnlySet<MeaningEffect> Of(RequirementSet set)
    {
        HashSet<MeaningEffect> reached = [];
        foreach (var requirement in set.Members)
            foreach (var effect in Of(requirement))
                reached.Add(effect);

        return reached;
    }
}
