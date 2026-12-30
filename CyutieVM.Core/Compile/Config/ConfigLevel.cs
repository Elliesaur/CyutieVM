using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents the compile settings of one level of a re-input build.</summary>
internal sealed class ConfigLevel
{
    /// <summary>Gets the protections this level's compile runs in order.</summary>
    [TomlPropertyName("protections")]
    public List<string>? Protections { get; set; }

    /// <summary>Gets how many shapes this level's regions are spread across.</summary>
    [TomlPropertyName("variant")]
    public int? Variant { get; set; }

    /// <summary>Gets how many blocks a method of this level emits twice.</summary>
    [TomlPropertyName("disperse")]
    public int? Disperse { get; set; }

    /// <summary>Gets the share of this level's block edges carrying an opaque predicate.</summary>
    [TomlPropertyName("opaque-edges")]
    public int? OpaqueEdges { get; set; }

    [TomlPropertyName("round-trip-passes")]
    public int? RoundTripPasses { get; set; }

    /// <summary>Gets how far from the cheapest a chosen form of this level may be.</summary>
    [TomlPropertyName("hardening-budget")]
    public double? HardeningBudget { get; set; }

    /// <summary>Gets whether this level's regions are re-encrypted as they run.</summary>
    [TomlPropertyName("metamorphic")]
    public bool? Metamorphic { get; set; }

    /// <summary>Gets whether this level's compile keeps the algorithms the level beneath kept as native code.</summary>
    [TomlPropertyName("crypto")]
    public string? Crypto { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
