using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
///     Gives every block a routine of its own. The next one is called by an address from a book that is written anew in
///     each run.
/// </summary>
internal sealed class PhoneBookProvider : DealtBlocksProvider
{
    public const string Name = "phone-book";

    public override string Form => Name;

    public override bool CallsByBook => true;

    protected override ulong Domain => 0x50_48_4F_4E_45_42_4F_4BUL;

    protected override int MostBlocks(FormParameters parameters)
    {
        return 1;
    }
}
