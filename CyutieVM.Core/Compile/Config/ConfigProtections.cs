using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

internal sealed class ConfigProtections
{
    /// <summary>Gets the protections in order. Each may have a run count after a colon.</summary>
    [TomlPropertyName("plan")]
    public List<string>? Plan { get; set; }

    /// <summary>Gets the protections to leave out.</summary>
    [TomlPropertyName("without")]
    public List<string>? Without { get; set; }

    /// <summary>Gets how many times the whole plan runs.</summary>
    [TomlPropertyName("rounds")]
    public int? Rounds { get; set; }

    [TomlPropertyName("disperse")]
    public int? Disperse { get; set; }

    [TomlPropertyName("opaque-edges")]
    public int? OpaqueEdges { get; set; }

    /// <summary>Gets how many times a body is lifted and lowered again.</summary>
    [TomlPropertyName("round-trip-passes")]
    public int? RoundTripPasses { get; set; }

    [TomlPropertyName("hardening")]
    public ConfigHardening? Hardening { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
