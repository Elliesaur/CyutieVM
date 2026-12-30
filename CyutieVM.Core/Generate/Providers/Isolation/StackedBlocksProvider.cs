using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Isolation;

/// <summary>
///     Claims the block of an entry from a stack kept by its thread. A block is created once per depth and reused.
/// </summary>
internal sealed class StackedBlocksProvider : IsolationFormBase
{
    public const string Name = "stacked-blocks";

    public override string Form => Name;

    protected override BlockClaim Claim => BlockClaim.Stacked;

    protected override string Recorded => "off-a-stack-each-thread-keeps";
}
