namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
/// Returns a fault as a sentinel that the caller checks. A receiver accepts it by a span of a chosen order.
/// </summary>
internal sealed class SentinelResultProvider : SpannedFaultsProvider
{
    public const string Name = "sentinel-answer";

    public override string Form => Name;

    protected override ulong Domain => 0x53_45_4E_54_49_4E_45_4CUL;
}
