using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Describes the positions of the store's arrays that are private to an entry.</summary>
internal sealed class IsolatedSpace
{
    private IsolatedSpace(IReadOnlyList<Divided> spaces)
    {
        Spaces = spaces;
    }

    internal readonly record struct Divided(ApiState Space, IReadOnlyList<(long From, long Locations)> Owned);

    public IReadOnlyList<Divided> Spaces { get; }

    public IReadOnlyList<(long From, long Locations)> Owned =>
        Merged([.. Spaces.SelectMany(one => one.Owned)]);

    public static IsolatedSpace Of(EngineBuild build)
    {
        var description = build.Description;
        if (!description.Set.Needs(Requirement.Store) || !description.Set.Needs(Requirement.ExtentAndLifetime))
            return new IsolatedSpace([]);

        var arrays = build.Api(Requirement.Store).GetStates(StoredClasses.PreRelatedLocations);
        var chosen = description.Of(Requirement.ExtentAndLifetime);
        if (FormCatalog.ProviderOf(chosen) is not IExtentAndLifetimeForm extent)
            throw new EmissionException(
                $"The Extent and lifetime form '{chosen.Form}' writes out no space and no run of it is an entry's.");

        var store = FormCatalog.StoreOf(description, "the engine");
        var parameters = description.Of(Requirement.Store).Parameters;
        Dictionary<ApiState, List<(long From, long Locations)>> owned = [];
        foreach (var array in arrays) owned[array] = [];

        List<(long From, long Locations)> In(LifetimeClass lifetime)
        {
            return store.ArrayOf(lifetime, parameters) is { } array ? owned[arrays[array]] : [];
        }

        Band(In(LifetimeClass.Temporary), extent, chosen.Parameters, LifetimeClass.Temporary);
        Band(In(LifetimeClass.Activation), extent, chosen.Parameters, LifetimeClass.Activation);

        if (description.Set.Needs(Requirement.Activation)
            && ClaimedRun.Of(description.Of(Requirement.Activation).Parameters) is { } claimed)
            Run(In(claimed.Lifetime), extent, chosen.Parameters, claimed.Lifetime, claimed.From, claimed.Locations);

        return new IsolatedSpace([.. arrays.Select(array => new Divided(array, Merged(owned[array])))]);
    }

    /// <summary>Returns how many positions of the space are private to an entry.</summary>
    public static long OwnedBy(FormDescription description)
    {
        if (!description.Set.Needs(Requirement.Store) || !description.Set.Needs(Requirement.ExtentAndLifetime))
            return 0;

        var chosen = description.Of(Requirement.ExtentAndLifetime);
        if (FormCatalog.ProviderOf(chosen) is not IExtentAndLifetimeForm extent) return 0;

        List<(long From, long Locations)> owned = [];
        Band(owned, extent, chosen.Parameters, LifetimeClass.Temporary);
        Band(owned, extent, chosen.Parameters, LifetimeClass.Activation);

        if (description.Set.Needs(Requirement.Activation)
            && ClaimedRun.Of(description.Of(Requirement.Activation).Parameters) is { } claimed)
            Run(owned, extent, chosen.Parameters, claimed.Lifetime, claimed.From, claimed.Locations);

        return Merged(owned).Sum(run => run.Locations);
    }

    private static void Band(
        List<(long From, long Locations)> owned,
        IExtentAndLifetimeForm extent,
        FormParameters parameters,
        LifetimeClass lifetime)
    {
        var bound = extent.Bound(lifetime, parameters);
        if (bound > 0) Run(owned, extent, parameters, lifetime, 0, bound);
    }

    private static void Run(
        List<(long From, long Locations)> owned,
        IExtentAndLifetimeForm extent,
        FormParameters parameters,
        LifetimeClass lifetime,
        long from,
        long locations)
    {
        var first = extent.AddressOf(lifetime, from, parameters);
        var last = extent.AddressOf(lifetime, from + locations - 1, parameters);
        if (last - first != locations - 1)
            throw new EmissionException(
                $"The {lifetime} class is not written contiguously from position {from} and no run of the space is "
                + "that many of its positions.");

        owned.Add((first, locations));
    }

    private static IReadOnlyList<(long From, long Locations)> Merged(List<(long From, long Locations)> owned)
    {
        List<(long From, long Locations)> merged = [];
        foreach (var (from, locations) in owned.OrderBy(run => run.From))
        {
            if (merged.Count > 0 && from <= merged[^1].From + merged[^1].Locations)
            {
                var (before, held) = merged[^1];
                merged[^1] = (before, Math.Max(before + held, from + locations) - before);

                continue;
            }

            merged.Add((from, locations));
        }

        return merged;
    }
}
