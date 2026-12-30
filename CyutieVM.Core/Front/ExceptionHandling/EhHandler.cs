using AsmResolver.DotNet;
using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Front.ExceptionHandling;

/// <summary>One handler clause of an <see cref="EhRegion" />.</summary>
internal sealed class EhHandler
{
    public required HandlerKind Kind { get; init; }

    /// <summary>
    ///     Gets the caught exception type or <c>null</c> unless the kind is <see cref="HandlerKind.Catch" />.
    /// </summary>
    public ITypeDescriptor? CatchType { get; init; }

    public required Block HandlerEntry { get; init; }

    /// <summary>Gets every block of the handler body including those of nested tries.</summary>
    public required IReadOnlyList<Block> HandlerBlocks { get; init; }

    /// <summary>Gets the blocks of the filter expression or <c>null</c> for other kinds.</summary>
    public IReadOnlyList<Block>? FilterBlocks { get; init; }

    internal void Drop(Block block)
    {
        if (HandlerBlocks is List<Block> handlerBlocks) handlerBlocks.Remove(block);
        if (FilterBlocks is List<Block> filterBlocks) filterBlocks.Remove(block);
    }
}
