using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Isolation;

/// <summary>Takes the block of an entry from a pool shared by every thread and returns it afterwards.</summary>
internal sealed class PooledBlocksProvider : IsolationFormBase
{
    public const string Name = "pooled-blocks";

    public override string Form => Name;

    protected override BlockClaim Claim => BlockClaim.Pooled;

    protected override string Recorded => "off-a-pool-every-thread-shares";
}
