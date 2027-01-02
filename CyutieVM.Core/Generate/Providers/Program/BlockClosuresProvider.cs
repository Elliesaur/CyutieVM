namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
/// Encodes a program as host routines that take the position. Each routine closes over its own share of the blocks.
/// </summary>
internal sealed class BlockClosuresProvider : DealtBlocksProvider
{
    public const string Name = "block-closures";

    public override string Form => Name;

    protected override ulong Domain => 0x42_4C_4F_43_4B_53_4F_46UL;
}
