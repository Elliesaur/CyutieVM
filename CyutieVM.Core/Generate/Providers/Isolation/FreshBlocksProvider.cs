using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Isolation;

/// <summary>Gives every entry a new copy of the block the engine opened in and discards it afterwards.</summary>
internal sealed class FreshBlocksProvider : IsolationFormBase
{
    public const string Name = "fresh-blocks";

    public override string Form => Name;

    protected override BlockClaim Claim => BlockClaim.Fresh;

    protected override string Recorded => "made-for-each-entry";
}
