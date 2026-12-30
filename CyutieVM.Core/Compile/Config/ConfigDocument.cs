using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents the config document before any names are resolved.</summary>
internal sealed class ConfigDocument
{
    /// <summary>Gets the schema version of the document. Unknown versions are rejected.</summary>
    [TomlPropertyName("schema")]
    public int Schema { get; set; }

    [TomlPropertyName("engine")]
    public ConfigEngine? Engine { get; set; }

    [TomlPropertyName("protections")]
    public ConfigProtections? Protections { get; set; }

    [TomlPropertyName("depth")]
    public ConfigDepth? Depth { get; set; }

    [TomlPropertyName("selection")]
    public ConfigSelection? Selection { get; set; }

    /// <summary>Gets the secret settings. The secret itself is never stored here.</summary>
    [TomlPropertyName("secret")]
    public ConfigSecret? Secret { get; set; }

    [TomlPropertyName("anti-debug")]
    public ConfigAntiDebug? AntiDebug { get; set; }

    [TomlPropertyName("parser-tricks")]
    public ConfigParserTricks? ParserTricks { get; set; }

    [TomlPropertyName("compile")]
    public ConfigCompile? Compile { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
