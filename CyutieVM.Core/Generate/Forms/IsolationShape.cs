namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes how one choice of the Isolation requirement gives each entry a block of its own.</summary>
internal sealed class IsolationShape
{
    public IsolationShape(BlockClaim claim, ulong order)
    {
        Claim = claim;
        Order = order;
    }

    public BlockClaim Claim { get; }

    /// <summary>Gets the value that the order of a block's own locations is chosen from.</summary>
    public ulong Order { get; }
}
