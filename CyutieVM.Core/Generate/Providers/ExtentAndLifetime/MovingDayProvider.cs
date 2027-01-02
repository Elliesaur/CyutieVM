using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>Puts every cell of a group at another place in each run. All groups are moved alike.</summary>
internal sealed class MovingDayProvider : BandsByDifferencesProvider
{
    public const string Name = "moving-day";

    public override string Form => Name;

    public override CellPlaces Places => CellPlaces.Turned;

    protected override ulong Domain => 0x4D_4F_56_49_4E_47_44_59UL;
}
