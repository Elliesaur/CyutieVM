using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Writes the initial value of every location a form keeps a value in before a program reads it.</summary>
internal static class EngineOpening
{
    /// <summary>Reads every location in which the forms of one description keep a value of their own.</summary>
    public static IReadOnlyList<InitialWord> Of(FormCatalog catalog, FormDescription description)
    {
        List<InitialWord> opened = [];
        foreach (var (_, _, word) in DeclaredOpenings(catalog, description)) opened.Add(word);

        return opened;
    }

    /// <summary>Writes the initial value of each given location as that location's own value.</summary>
    public static void Write(
        IEngineTarget target, HostWords related, IReadOnlyList<InitialWord> opened, Action<InitialWord> stores)
    {
        foreach (var word in opened)
            if (related.RunKeys(target, word.Where))
                stores(word);
            else
                related.Put(target, word.Where, word.At, word.Value);
    }

    /// <summary>
    /// Names every location in which two forms keep a value and every location that no class or grant contains.
    /// </summary>
    public static void RefuseUnusedOpening(
        FormCatalog catalog, FormDescription description, List<string> refusals)
    {
        Dictionary<(LifetimeClass Where, long At), string> taken = [];
        foreach (var (requirement, form, word) in DeclaredOpenings(catalog, description))
        {
            var opens = $"opens {StoredClasses.Named(word.Where)} {word.At} for {requirement} as '{form}'";
            if (!taken.TryAdd((word.Where, word.At), $"{requirement} as '{form}'"))
                refusals.Add($"{opens} where {taken[(word.Where, word.At)]} keeps a word of its own");

            if (Bound(catalog, description, word.Where) is { } bound && word.At >= bound)
                refusals.Add($"{opens} of a class that has only {bound} locations in the chosen Store form");

            foreach (var (claimed, chosen) in description.Forms)
            {
                if (ClaimedRun.Of(chosen.Parameters) is not { } run || run.Lifetime != word.Where) continue;
                if (word.At < run.From || word.At >= run.From + run.Locations) continue;

                refusals.Add($"{opens} inside the run {claimed} as '{chosen.Form}' claims from {run.From}");
            }
        }
    }

    private static IReadOnlyList<(Requirement Requirement, string Form, InitialWord Word)> DeclaredOpenings(
        FormCatalog catalog, FormDescription description)
    {
        List<(Requirement, string, InitialWord)> stated = [];
        foreach (var requirement in FormDependencies.Order)
        {
            if (!description.Forms.TryGetValue(requirement, out var chosen)) continue;
            if (catalog.Find(requirement, chosen.Form) is not IFormProvider provider) continue;

            foreach (var word in provider.Opens(chosen.Parameters))
                stated.Add((requirement, chosen.Form, word));
        }

        return stated;
    }

    private static int? Bound(FormCatalog catalog, FormDescription description, LifetimeClass lifetime)
    {
        if (!description.Forms.TryGetValue(Requirement.Store, out var chosen)) return null;

        return catalog.Find(Requirement.Store, chosen.Form) is IStoreForm store
            ? store.Bound(lifetime, chosen.Parameters)
            : null;
    }
}
