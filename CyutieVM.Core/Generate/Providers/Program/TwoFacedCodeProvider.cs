using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
///     Lays the routines of two blocks over each other. They share every instruction that is alike and the number of
///     the block says which of the two runs.
/// </summary>
internal sealed class TwoFacedCodeProvider : DealtBlocksProvider
{
    public const string Name = "two-faced-code";

    public override string Form => Name;

    protected override bool SharesBodies => true;

    protected override ulong Domain => 0x54_57_4F_46_41_43_45_44UL;

    protected override int MostBlocks(FormParameters parameters)
    {
        return 1;
    }
}
