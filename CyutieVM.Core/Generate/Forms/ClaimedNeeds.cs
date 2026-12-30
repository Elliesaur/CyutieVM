using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal static class ClaimedNeeds
{
    private const long LeastGranted = 1024;

    /// <summary>Returns the fewest positions of one class that a form of one requirement may claim.</summary>
    public static long Of(Requirement requirement, LifetimeClass lifetime, RequirementSet set)
    {
        var needed = 0L;
        foreach (var provider in FormCatalog.Providers)
        {
            if (provider.Requirement != requirement || provider is not IClaimsRun claiming) continue;

            needed = Math.Max(needed, claiming.ClaimsFor(lifetime, set));
        }

        return needed;
    }

    /// <summary>Returns how many positions of one class the claimants chosen after one requirement need.</summary>
    public static long After(Requirement asking, LifetimeClass lifetime, RequirementSet set)
    {
        var reached = false;
        var needed = 0L;
        foreach (var requirement in FormDependencies.Order)
        {
            if (requirement == asking)
            {
                reached = true;

                continue;
            }

            if (!reached || !set.Needs(requirement)) continue;

            needed += Of(requirement, lifetime, set);
        }

        return needed;
    }

    /// <summary>Returns the fewest positions of the dynamic class the grant allocates for one set.</summary>
    public static long Granted(RequirementSet set)
    {
        var needed = LeastGranted;
        foreach (var provider in FormCatalog.Providers)
            if (provider is IAllocatesRun allocating && set.Needs(provider.Requirement))
                needed = Math.Max(needed, allocating.AllocatedFor(set));

        return needed;
    }

    public static void RefuseEmptyClaim(FormDescription claimed, List<string> refusals)
    {
        foreach (var (requirement, chosen) in claimed.Forms)
        {
            if (ClaimedRun.Of(chosen.Parameters) is not { } run) continue;

            var needed = FormCatalog.ProviderOf(chosen) is IClaimsRun claiming
                ? claiming.ClaimsFor(run.Lifetime, claimed.Set)
                : 0;

            if (needed < 1)
                refusals.Add(
                    $"claims {run.Locations} {run.Lifetime} positions for {requirement} as '{chosen.Form}' and has no "
                    + "need of that class. The grant divides it by the draw order");
            else if (run.Locations < needed)
                refusals.Add(
                    $"claims {run.Locations} {run.Lifetime} positions for {requirement} as '{chosen.Form}' but needs "
                    + $"{needed}. The grant reserves more than the form has");
        }
    }
}
