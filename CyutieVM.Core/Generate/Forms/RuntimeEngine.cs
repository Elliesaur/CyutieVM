using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes the engine written by this compiler's own lowering.</summary>
internal static class RuntimeEngine
{
    private const ulong Domain = 0x57_52_49_54_54_45_4EUL;

    private static readonly Requirement[] Served =
    [
        Requirement.ExtentAndLifetime, Requirement.Store, Requirement.Program, Requirement.Progress
    ];

    private static readonly (Requirement Requirement, string Form)[] Forms =
    [
        (Requirement.ExtentAndLifetime, FourBandsProvider.Name),
        (Requirement.Store, RegisterFileAndCellsProvider.Name),
        (Requirement.Program, PackedBytesProvider.Name)
    ];

    public static FormDescription Described(ulong seed, FormCatalog catalog)
    {
        var words = new WordStream(seed, Domain);
        var description = FormDescription.Over(RequirementSet.Of(Served, 1, 1));
        foreach (var (requirement, form) in Forms)
        {
            var provider = catalog.Find(requirement, form)
                ?? throw new FormCompositionException(
                    $"This compiler's own lowering writes {requirement} as '{form}' but no provider implements it. The "
                    + "form has no price.");

            description = description.With(provider.Choose(words.Next(), description));
        }

        return description;
    }
}
