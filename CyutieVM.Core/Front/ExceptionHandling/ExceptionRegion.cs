namespace CyutieVM.Core.Front.ExceptionHandling;

internal sealed class ExceptionRegion
{
    public required HandlerKind Kind { get; init; }

    public required int TryStart { get; init; }

    public required int TryEnd { get; init; }

    public required int HandlerStart { get; init; }

    public required int HandlerEnd { get; init; }

    /// <summary>Gets the type token of a catch clause or the filter offset of a filter.</summary>
    public int TypeTokenOrFilterOffset { get; init; }
}
