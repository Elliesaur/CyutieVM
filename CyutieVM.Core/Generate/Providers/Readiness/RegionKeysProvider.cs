namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>Stages each part under a separately derived value. No part's key can be reached from another.</summary>
internal sealed class RegionKeysProvider : SeparateKeysProvider
{
    public const string Name = "per-region-independent-keys";

    public override string Form => Name;

    protected override ulong Domain => 0x41_50_41_52_54_52_47_4EUL;
}
