namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>
/// Keeps the next operation in a location of the store and redirects it by a rotated value keyed by the position.
/// </summary>
internal sealed class StoreTurnedJumpProvider : TurnedNameProvider
{
    public const string Name = "next-in-store-by-turned-word";

    public override string Form => Name;

    protected override ulong Domain => 0x54_55_52_4E_45_44_57_44UL;
}
