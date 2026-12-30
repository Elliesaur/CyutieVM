namespace CyutieVM.Core.Generate.Forms;

/// <summary>Specifies how an entry allocates the block of locations its activation runs in.</summary>
internal enum BlockClaim
{
    /// <summary>Takes the next block of a per-thread stack. The stack is created once per depth and reused.</summary>
    Stacked,

    /// <summary>Creates a copy of the block the engine opened in and discards it afterwards.</summary>
    Fresh,

    /// <summary>
    ///     Takes a block from a shared pool and initializes it from the block the engine opened in. The block returns
    ///     to the pool afterwards.
    /// </summary>
    Pooled
}
