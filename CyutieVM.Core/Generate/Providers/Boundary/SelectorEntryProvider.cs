namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>
/// Provides one host call for all services and tells them apart by a selector. A reference is stored above the store.
/// </summary>
internal sealed class SelectorEntryProvider : OneEntryProvider
{
    public const string Name = "one-entry-with-selector";

    public override string Form => Name;

    protected override ulong Domain => 0x42_4F_55_4E_44_53_45_4CUL;
}
