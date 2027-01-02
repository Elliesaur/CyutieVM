namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes how one choice of the Isolation requirement gives each entry a block of its own.</summary>
internal sealed class IsolationShape
{
    public IsolationShape(BlockClaim claim, BlockWords words, ulong order)
    {
        Claim = claim;
        Words = words;
        Order = order;
    }

    public BlockClaim Claim { get; }

    public BlockWords Words { get; }

    /// <summary>Gets the value that the order of a block's own locations is chosen from.</summary>
    public ulong Order { get; }
}
