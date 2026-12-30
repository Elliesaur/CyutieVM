namespace CyutieVM.Core.Compile.Depth;

/// <summary>Represents the compile settings a document gives one level of a re-input build.</summary>
internal sealed record LevelSettings
{
    /// <summary>Gets the protections of the level's compile in the syntax of a plan.</summary>
    public string? Protections { get; init; }

    /// <summary>Gets how many shapes the level's regions are spread across.</summary>
    public int? Variant { get; init; }

    /// <summary>Gets how many blocks a method of the level emits twice.</summary>
    public int? Dispersal { get; init; }

    /// <summary>Gets the share of the level's block edges carrying an opaque predicate.</summary>
    public int? OpaqueEdges { get; init; }

    public int? RoundTripPasses { get; init; }

    /// <summary>Gets how far from the cheapest a chosen form of the level may be.</summary>
    public double? HardeningBudget { get; init; }

    /// <summary>Gets whether the level's regions are re-encrypted as they run.</summary>
    public bool? Metamorphic { get; init; }

    /// <summary>Gets whether the level's compile keeps the algorithms the level beneath kept as native code.</summary>
    public bool? CryptoNative { get; init; }
}
