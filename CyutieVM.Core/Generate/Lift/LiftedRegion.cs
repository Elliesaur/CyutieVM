using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>One region around a lifted method's runs.</summary>
internal sealed class LiftedRegion
{
    /// <summary>Gets the run whose head is the receiver this region surrounds.</summary>
    public required int Receiver { get; init; }

    /// <summary>Gets the block where that receiver's run begins.</summary>
    public required Block Entry { get; init; }

    public int? Enclosing { get; init; }

    /// <summary>Gets the run this region's activation is waiting for or <c>null</c> if there is none.</summary>
    public int? Pending { get; init; }

    /// <summary>
    ///     Gets the run that enters the extent containing this region's run or <c>null</c> if there is none.
    /// </summary>
    public int? Enters { get; init; }

    /// <summary>
    ///     Gets the first run of the filter that decides whether this region accepts or <c>null</c> if it has none.
    /// </summary>
    public int? Filter { get; init; }
}
