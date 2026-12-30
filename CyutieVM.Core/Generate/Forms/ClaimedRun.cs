using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     Represents the run of one lifetime class that a form claims outside the grant that distributes the class.
/// </summary>
internal static class ClaimedRun
{
    private const string Class = "claimed-class";

    private const string From = "claimed-from";

    private const string Locations = "claimed-locations";

    public static FormParameters Claiming(
        FormParameters parameters, LifetimeClass lifetime, long from, long locations)
    {
        if (from < 0)
            throw new ArgumentOutOfRangeException(
                nameof(from), from, "A run begins at a position of its class or past it.");
        if (locations < 1)
            throw new ArgumentOutOfRangeException(
                nameof(locations), locations, "A claimed run holds a position or more.");

        return parameters
            .WithChoice(Class, lifetime.ToString())
            .WithNumber(From, from)
            .WithNumber(Locations, locations);
    }

    /// <summary>Returns the run a form claims or <see langword="null" />.</summary>
    public static (LifetimeClass Lifetime, long From, long Locations)? Of(FormParameters parameters)
    {
        if (!parameters.Choices.TryGetValue(Class, out var named)) return null;

        return (Enum.Parse<LifetimeClass>(named), parameters.Number(From), parameters.Number(Locations));
    }

    /// <summary>Returns the first position of one class that no claimed run covers.</summary>
    public static long Above(FormDescription claimed, LifetimeClass lifetime, long least)
    {
        var free = least;
        foreach (var (_, chosen) in claimed.Forms)
        {
            if (Of(chosen.Parameters) is not { } run || run.Lifetime != lifetime) continue;

            free = Math.Max(free, run.From + run.Locations);
        }

        return free;
    }

    public static void RefuseOverlap(FormDescription claimed, List<string> refusals)
    {
        List<(Requirement Requirement, string Form, LifetimeClass Lifetime, long From, long Locations)> runs = [];
        foreach (var (requirement, chosen) in claimed.Forms)
            if (Of(chosen.Parameters) is { } run)
                runs.Add((requirement, chosen.Form, run.Lifetime, run.From, run.Locations));

        for (var one = 0; one < runs.Count; one++)
        for (var other = one + 1; other < runs.Count; other++)
        {
            if (runs[one].Lifetime != runs[other].Lifetime) continue;
            if (runs[one].From >= runs[other].From + runs[other].Locations
                || runs[other].From >= runs[one].From + runs[one].Locations)
                continue;

            refusals.Add(
                $"holds {runs[one].Lifetime} positions {runs[one].From} up for {runs[one].Requirement} as "
                + $"'{runs[one].Form}' and positions {runs[other].From} up for {runs[other].Requirement} as "
                + $"'{runs[other].Form}' that overlap");
        }

        var laid = claimed.Set.Needed.MemoryPositions;
        foreach (var run in runs)
        {
            if (run.Lifetime != LifetimeClass.Dynamic || run.From >= laid) continue;

            refusals.Add(
                $"places its own memory in the first {laid} {LifetimeClass.Dynamic} positions and reserves positions "
                + $"{run.From} up for {run.Requirement} as '{run.Form}' that overlap");
        }
    }
}
