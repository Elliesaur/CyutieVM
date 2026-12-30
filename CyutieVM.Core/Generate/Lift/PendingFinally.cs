using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;

namespace CyutieVM.Core.Generate.Lift;

internal sealed class PendingFinally
{
    public required Block Entry { get; init; }

    /// <summary>Gets the blocks of the run. They are reachable from nowhere else.</summary>
    public required IReadOnlySet<Block> Island { get; init; }

    public required EhRegion Region { get; init; }

    public required Block Enters { get; init; }
}
