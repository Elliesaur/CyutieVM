namespace CyutieVM.Core.Protection.Model;

/// <summary>Orders the protections that a plan selects and counts their runs.</summary>
public static class ProtectionOrder
{
    /// <summary>Determines which protections run and how many times each runs.</summary>
    /// <param name="registry">Every protection this build could run.</param>
    /// <param name="plan">What the build requested.</param>
    /// <returns>The protections in run order with the number of times each runs.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    ///     Occurs when the plan names an unlisted protection or one twice, repeats or targets a stage of a
    ///     non-repeatable protection, targets a missing stage or omits a selected protection's dependency.
    /// </exception>
    public static IReadOnlyList<(IProtection Protection, int Times)> Of(
        IReadOnlyList<IProtection> registry, ProtectionPlan plan)
    {
        if (registry is null) throw new ArgumentNullException(nameof(registry));
        if (plan is null) throw new ArgumentNullException(nameof(plan));

        var known = registry.ToDictionary(protection => protection.Name, StringComparer.Ordinal);
        Dictionary<string, int> requested = new(StringComparer.Ordinal);
        HashSet<string> aimedInto = new(StringComparer.Ordinal);
        HashSet<(string, string)> aimed = [];
        Dictionary<string, int> listed = new(StringComparer.Ordinal);

        foreach (var selection in plan.Protections)
        {
            if (!known.TryGetValue(selection.Name, out var protection))
                throw new ArgumentException(
                    $"No protection is named '{selection.Name}'. This build knows "
                    + $"{string.Join(", ", known.Keys)}.", nameof(plan));

            if (selection.Times < 1)
                throw new ArgumentException(
                    $"The protection '{selection.Name}' is requested {selection.Times} times. Leave it out of the plan "
                    + "instead of requesting it fewer than once.", nameof(plan));

            listed.TryAdd(selection.Name, listed.Count);

            if (selection.Stage is { } stage)
            {
                if (!protection.Repeatable)
                    throw new ArgumentException(
                        $"The plan aims at the stage '{stage}' of '{selection.Name}' but that protection says it is "
                        + "not repeatable. Running one of its stages again does nothing more.",
                        nameof(plan));

                if (protection.Phase != ProtectionPhase.Runtime)
                    throw new ArgumentException(
                        $"The plan aims at the stage '{stage}' of '{selection.Name}' but that protection rewrites the "
                        + "program as one step and has no stages to aim at.", nameof(plan));

                if (protection.Stages.Count > 0 && protection.Stages.All(one => one.Name != stage))
                    throw new ArgumentException(
                        $"The protection '{selection.Name}' has no stage named '{stage}'. Its stages are "
                        + $"{string.Join(", ", protection.Stages.Select(one => one.Name))}.", nameof(plan));

                if (!aimed.Add((selection.Name, stage)))
                    throw new ArgumentException(
                        $"The plan aims at the stage '{stage}' of '{selection.Name}' twice.", nameof(plan));

                aimedInto.Add(selection.Name);
                continue;
            }

            if (selection.Times > 1 && !protection.Repeatable)
                throw new ArgumentException(
                    $"The protection '{selection.Name}' is requested {selection.Times} times and says it is not "
                    + "repeatable. Running it again changes nothing and the plan would not do what it "
                    + "says.", nameof(plan));

            if (!requested.TryAdd(selection.Name, selection.Times))
                throw new ArgumentException(
                    $"The plan names the protection '{selection.Name}' twice. Name it once with how many "
                    + "times it runs.", nameof(plan));
        }

        foreach (var name in aimedInto) requested.TryAdd(name, 1);

        // An empty plan runs every protection once unless it is marked to run none.
        if (requested.Count == 0 && !plan.RunsNothing)
            foreach (var protection in registry)
                requested[protection.Name] = 1;

        foreach (var name in plan.Without)
        {
            if (!known.ContainsKey(name))
                throw new ArgumentException(
                    $"No protection is named '{name}'. This build knows {string.Join(", ", known.Keys)}.",
                    nameof(plan));

            if (listed.ContainsKey(name))
                throw new ArgumentException($"The plan both selects '{name}' and leaves it out.", nameof(plan));

            requested.Remove(name);
        }

        foreach (var (name, _) in requested)
        foreach (var dependency in known[name].After)
            if (!requested.ContainsKey(dependency))
                throw new ArgumentException(
                    $"The protection '{name}' must follow '{dependency}' but this plan does not select it. Select it "
                    + "or leave both out.", nameof(plan));

        List<(IProtection, int)> ordered = [];
        foreach (var protection in SortProtections(registry, requested, listed, known))
            ordered.Add((protection, requested[protection.Name]));

        return ordered;
    }

    /// <summary>Returns how many times each selected stage runs per run of its protection.</summary>
    internal static IReadOnlyDictionary<string, int> StagesAimed(IProtection protection, ProtectionPlan plan)
    {
        Dictionary<string, int> aimed = new(StringComparer.Ordinal);
        foreach (var selection in plan.Protections)
            if (selection.Stage is { } stage && selection.Name == protection.Name)
                aimed[stage] = selection.Times;

        return aimed;
    }

    private static IEnumerable<IProtection> SortProtections(
        IReadOnlyList<IProtection> registry,
        IReadOnlyDictionary<string, int> requested,
        IReadOnlyDictionary<string, int> listed,
        IReadOnlyDictionary<string, IProtection> known)
    {
        HashSet<string> placed = new(StringComparer.Ordinal);
        var remaining = registry
            .Select((protection, at) => (Protection: protection, At: at))
            .Where(entry => requested.ContainsKey(entry.Protection.Name))
            .OrderBy(entry => listed.TryGetValue(entry.Protection.Name, out var at) ? at : int.MaxValue)
            .ThenBy(entry => entry.At)
            .Select(entry => entry.Protection)
            .ToList();

        while (remaining.Count > 0)
        {
            var next = remaining.FirstOrDefault(protection =>
                protection.After.All(dependency => placed.Contains(dependency)));

            if (next is null)
                throw new ArgumentException(
                    "The selected protections name a cycle in what must follow what: "
                    + string.Join(", ", remaining.Select(protection => protection.Name)));

            placed.Add(next.Name);
            remaining.Remove(next);

            yield return known[next.Name];
        }
    }
}
