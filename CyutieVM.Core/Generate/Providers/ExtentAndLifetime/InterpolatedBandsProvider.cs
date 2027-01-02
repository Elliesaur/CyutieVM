namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>
/// Places the four lifetime classes as bands of one space. A polynomial over the class computes each origin.
/// </summary>
internal sealed class InterpolatedBandsProvider : BandsByDifferencesProvider
{
    public const string Name = "interpolated-bands";

    public override string Form => Name;

    protected override ulong Domain => 0x49_4E_54_45_52_50_4F_4CUL;
}
