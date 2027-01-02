using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>
///     Shuffles every group of cells in its own way in each run. Two neighbors are never a fixed distance apart.
/// </summary>
internal sealed class ConfettiProvider : BandsByDifferencesProvider
{
    public const string Name = "confetti";

    public override string Form => Name;

    public override CellPlaces Places => CellPlaces.Shuffled;

    protected override ulong Domain => 0x43_4F_4E_46_45_54_54_49UL;
}
