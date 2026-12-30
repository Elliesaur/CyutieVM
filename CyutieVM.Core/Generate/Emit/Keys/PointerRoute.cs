namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>One way of getting an address inside the image.</summary>
internal sealed class PointerRoute
{
    /// <summary>
    ///     Gets whether the address lies in the metadata. A reading elsewhere stops at the count <see cref="Locate" />
    ///     leaves.
    /// </summary>
    public bool InMetadata { get; init; } = true;

    public required Action<PointerSite, PointerTargets> Choose { get; init; }

    public required Action<PointerCode> Locate { get; init; }

    /// <summary>
    ///     Gets what returns the bytes of the final image at the address. They may be fewer than the site reads.
    /// </summary>
    public required Func<ImageParts, PointerSite, ReadOnlyMemory<byte>> Bytes { get; init; }

    /// <summary>
    ///     Gets what returns a number known only from the final image. It is <c>null</c> when the way needs none.
    /// </summary>
    public Func<ImageParts, PointerSite, long>? Argument { get; init; }
}
