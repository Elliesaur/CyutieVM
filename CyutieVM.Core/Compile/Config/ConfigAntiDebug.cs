using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

internal sealed class ConfigAntiDebug
{
    /// <summary>Gets the level of anti-debug checking and of data corruption under instrumentation.</summary>
    [TomlPropertyName("level")]
    public string? Level { get; set; }

    /// <summary>Gets the process facts the artifact checks. All of them are checked when this is omitted.</summary>
    [TomlPropertyName("readers")]
    public List<string>? Readers { get; set; }

    [TomlPropertyName("keyed")]
    public string? Keyed { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
