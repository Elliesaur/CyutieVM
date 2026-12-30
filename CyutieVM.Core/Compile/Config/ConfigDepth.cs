using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

internal sealed class ConfigDepth
{
    [TomlPropertyName("depth")]
    public int? Depth { get; set; }

    /// <summary>Gets the methods placed at a level, each as a type, a member and a level.</summary>
    [TomlPropertyName("placed")]
    public List<string>? Placements { get; set; }

    [TomlPropertyName("offload")]
    public string? Offload { get; set; }

    [TomlPropertyName("offload-level")]
    public int? OffloadLevel { get; set; }

    [TomlPropertyName("level-bodies")]
    public int? LevelBodies { get; set; }

    /// <summary>Gets whether a level's opcodes are encoded per region or left canonical.</summary>
    [TomlPropertyName("level-opcodes")]
    public string? LevelOpcodes { get; set; }

    /// <summary>Gets the settings of each level of a re-input build by level number.</summary>
    [TomlPropertyName("level")]
    public Dictionary<string, ConfigLevel>? Level { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
