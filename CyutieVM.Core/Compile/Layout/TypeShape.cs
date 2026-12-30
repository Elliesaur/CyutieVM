namespace CyutieVM.Core.Compile.Layout;

internal sealed class TypeShape
{
    /// <summary>Gets the unique id that seeds the type's opaque key.</summary>
    public required int TypeId { get; init; }

    /// <summary>Gets the type's name for diagnostics.</summary>
    public required string Name { get; init; }

    public required ObjectLayout Layout { get; init; }

    /// <summary>Gets the program index of the override for each virtual slot.</summary>
    public IReadOnlyList<int> DispatchTargets { get; init; } = [];

    /// <summary>
    ///     Gets the cells of an instance that may contain a reference or <c>null</c> when none were computed.
    /// </summary>
    public IReadOnlyList<int>? ReferenceCells { get; init; }
}
