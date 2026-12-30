namespace CyutieVM.Core.Select.Sets;

/// <summary>Determines which senses a set's jumps can decide.</summary>
internal static class BranchSupport
{
    private const int LongestPlan = 2;

    public static IReadOnlyDictionary<BranchSense, BranchPlan> Of(SetDefinition set)
    {
        return Of(Jumps(set));
    }

    public static IReadOnlyDictionary<BranchSense, BranchPlan> Of(IReadOnlyList<BranchSense> jumps)
    {
        Dictionary<BranchSense, BranchPlan> found = [];
        foreach (var sense in BranchSenses.All)
            if (Plan(jumps, sense) is { } plan)
                found[sense] = plan;

        return found;
    }

    public static IReadOnlyList<BranchSense> Jumps(SetDefinition set)
    {
        return
        [
            .. set.Operations
                .Where(operation => operation.Group == OperationGroup.Conditional)
                .Select(operation => operation.TransfersOn)
        ];
    }

    private static BranchPlan? Plan(IReadOnlyList<BranchSense> jumps, BranchSense sense)
    {
        for (var length = 1; length <= LongestPlan; length++)
        foreach (var candidate in Candidates(jumps, length))
            if (Decides(candidate, sense))
                return candidate;

        return null;
    }

    private static IEnumerable<BranchPlan> Candidates(IReadOnlyList<BranchSense> jumps, int length)
    {
        foreach (var chosen in Sequences(jumps, length))
        foreach (var arms in Assignments(length))
        foreach (var fall in (BranchArm[])[BranchArm.WhenTrue, BranchArm.WhenFalse])
        {
            List<BranchStep> steps = [];
            for (var i = 0; i < length; i++) steps.Add(new BranchStep(chosen[i], arms[i]));
            yield return new BranchPlan(steps, fall);
        }
    }

    private static IEnumerable<IReadOnlyList<BranchSense>> Sequences(
        IReadOnlyList<BranchSense> jumps, int length)
    {
        if (length == 0)
        {
            yield return [];
            yield break;
        }

        foreach (var shorter in Sequences(jumps, length - 1))
        foreach (var jump in jumps)
        {
            if (shorter.Contains(jump)) continue;
            yield return [.. shorter, jump];
        }
    }

    private static IEnumerable<BranchArm[]> Assignments(int length)
    {
        for (var mask = 0; mask < 1 << length; mask++)
        {
            var arms = new BranchArm[length];
            for (var i = 0; i < length; i++)
                arms[i] = ((mask >> i) & 1) == 0 ? BranchArm.WhenTrue : BranchArm.WhenFalse;

            yield return arms;
        }
    }

    private static bool Decides(BranchPlan plan, BranchSense sense)
    {
        foreach (var outcome in BranchSenses.Outcomes)
        {
            var reached = plan.Fall;
            foreach (var step in plan.Steps)
                if (BranchSenses.FiresOn(step.Jump, outcome))
                {
                    reached = step.Arm;
                    break;
                }

            var wanted = BranchSenses.FiresOn(sense, outcome) ? BranchArm.WhenTrue : BranchArm.WhenFalse;
            if (reached != wanted) return false;
        }

        return true;
    }
}
