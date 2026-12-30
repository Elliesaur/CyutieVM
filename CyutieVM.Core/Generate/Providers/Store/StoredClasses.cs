using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

internal static class StoredClasses
{
    public const string AddressableLocations = "addressable-locations";

    /// <summary>The name of the published run that contains the values the compiler relates.</summary>
    public const string PreRelatedLocations = "holds-a-related-word";

    public static IReadOnlyList<LifetimeClass> Every { get; } = Enum.GetValues<LifetimeClass>();

    public static long Ordinal(LifetimeClass lifetime)
    {
        return (long)lifetime;
    }

    public static string Bounded(LifetimeClass lifetime)
    {
        return $"{Named(lifetime)}-bound";
    }

    public static string Named(LifetimeClass lifetime)
    {
        return lifetime switch
        {
            LifetimeClass.Temporary => "temporary",
            LifetimeClass.Activation => "activation",
            LifetimeClass.Dynamic => "dynamic",
            LifetimeClass.Constant => "constant",
            _ => throw new FormCompositionException($"No class of a Store form has {lifetime}.")
        };
    }

    public static MeaningValue Reading(ApiMethod reads, ValuePlacement from, IEngineTarget target)
    {
        return StoreSite.Read(target, reads, Classed(from, target), Positioned(from, target));
    }

    public static void Writing(ApiMethod writes, MeaningValue word, ValuePlacement to, IEngineTarget target)
    {
        StoreSite.Write(target, writes, Classed(to, target), Positioned(to, target), word);
    }

    public static long AddressOf(FormDescription description, ValuePlacement to)
    {
        return ExtentOf(description).AddressOf(
            to.Value.Lifetime,
            unchecked((long)to.Word()),
            description.Of(Requirement.ExtentAndLifetime).Parameters);
    }

    /// <summary>
    /// Writes related values into the locations of some placements and writes consecutive ones as one run.
    /// </summary>
    public static void PutRun(
        FormDescription description,
        ApiState held,
        IReadOnlyList<long> related,
        IReadOnlyList<ValuePlacement> to,
        IEngineTarget target)
    {
        if (related.Count != to.Count)
            throw new EmissionException($"{related.Count} values are placed in {to.Count} locations.");

        if (to.Count == 0) return;

        var addresses = new long[to.Count];
        var consecutive = true;
        for (var at = 0; at < addresses.Length; at++)
        {
            addresses[at] = AddressOf(description, to[at]);
            consecutive &= addresses[at] == addresses[0] + at;
        }

        if (consecutive)
        {
            target.WriteRun(held, addresses[0], related);

            return;
        }

        for (var at = 0; at < addresses.Length; at++)
            target.Write(
                held, target.Constant(WordMasks.Word, related[at]), target.Constant(WordMasks.Word, addresses[at]));
    }

    public static IExtentAndLifetimeForm ExtentOf(FormDescription chosenSoFar)
    {
        var chosen = chosenSoFar.Of(Requirement.ExtentAndLifetime);

        return FormCatalog.ProviderOf(chosen) as IExtentAndLifetimeForm
               ?? throw new FormCompositionException(
                   $"The Extent and lifetime form '{chosen.Form}' grants no extent. A Store form has no room for a "
                   + "location.");
    }

    /// <summary>Returns the size of a run that covers every address the chosen Extent form returns.</summary>
    public static long CellsOver(IExtentAndLifetimeForm extent, FormParameters granted)
    {
        var widest = 0L;
        foreach (var lifetime in Every)
        {
            var bound = extent.Bound(lifetime, granted);
            if (bound < 1)
                throw new FormCompositionException(
                    $"The chosen Extent form bounds the {Named(lifetime)} class at {bound}. A Store form has none of "
                    + "it.");

            widest = Math.Max(widest, extent.AddressOf(lifetime, bound - 1, granted));
        }

        return widest + 1;
    }

    private static MeaningValue Classed(ValuePlacement placement, IEngineTarget target)
    {
        return target.Constant(WordMasks.Word, Ordinal(placement.Value.Lifetime));
    }

    private static MeaningValue Positioned(ValuePlacement placement, IEngineTarget target)
    {
        return target.Constant(WordMasks.Word, unchecked((long)placement.Word()));
    }
}
