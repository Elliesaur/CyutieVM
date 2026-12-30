using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Front.ExceptionHandling;

/// <summary>One try region with its handlers.</summary>
internal sealed class EhRegion
{
    public EhRegion? Parent { get; init; }

    /// <summary>Gets every block of the protected body including those of nested tries.</summary>
    public required IReadOnlyList<Block> ProtectedBlocks { get; init; }

    /// <summary>Gets this region's handlers in the order of the CIL exception handler table.</summary>
    public required IReadOnlyList<EhHandler> Handlers { get; init; }

    internal void Drop(Block block)
    {
        if (ProtectedBlocks is List<Block> protectedBlocks) protectedBlocks.Remove(block);

        foreach (var handler in Handlers)
            handler.Drop(block);
    }
}
