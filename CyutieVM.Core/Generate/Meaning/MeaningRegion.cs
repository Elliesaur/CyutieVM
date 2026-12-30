namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Represents the extent of a program that a receiver surrounds.</summary>
internal sealed class MeaningRegion
{
    /// <summary>Gets the position where control goes when a fault reaches this region.</summary>
    public required int Receiver { get; init; }

    /// <summary>Gets the region enclosing this one or <c>null</c> if it is the outermost of its activation.</summary>
    public int? Enclosing { get; init; }

    /// <summary>
    ///     Gets the start of the run this region's activation must still execute or <c>null</c> if there is none.
    /// </summary>
    public int? Pending { get; init; }

    /// <summary>
    ///     Gets the start of the filter that decides whether this region accepts or <c>null</c> if it has none.
    /// </summary>
    public int? Filter { get; init; }
}
