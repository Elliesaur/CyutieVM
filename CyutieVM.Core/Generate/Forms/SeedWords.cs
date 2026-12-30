using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Derives the values a form's writer reads through the build's chosen Seed form.</summary>
internal sealed class SeedWords
{
    private readonly ISeedForm _form;
    private readonly FormParameters _parameters;
    private readonly ulong _seed;

    public SeedWords(ISeedForm form, ulong seed, FormParameters parameters)
    {
        _form = form;
        _parameters = parameters;
        _seed = seed;
    }

    /// <summary>Throws if no written provider implements the description's Seed form.</summary>
    public static SeedWords Over(FormDescription description, ulong seed)
    {
        var chosen = description.Of(Requirement.Seed);

        return new SeedWords(
            FormCatalog.ProviderOf(chosen) as ISeedForm
            ?? throw new FormCompositionException(
                $"The Seed form '{chosen.Form}' derives no word for the forms above it to read."),
            seed,
            chosen.Parameters);
    }

    /// <summary>Uses the seed that an artifact of this description recovers.</summary>
    public static SeedWords Recovered(FormDescription description, ulong seed)
    {
        var chosen = description.Of(Requirement.Seed);
        var form = FormCatalog.ProviderOf(chosen) as ISeedForm
                   ?? throw new FormCompositionException(
                       $"The Seed form '{chosen.Form}' recovers no seed. The compiler cannot derive the words that its "
                       + "engine derives.");

        return Over(description, form.Recovered(seed, chosen.Parameters));
    }

    /// <summary>Returns the same value as the routine published by the Seed form.</summary>
    public ulong Of(ulong domain, int ordinal)
    {
        return _form.DeriveWord(_seed, domain, ordinal, _parameters);
    }
}
