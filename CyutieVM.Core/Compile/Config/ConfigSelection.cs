using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents the members a build includes when it takes only a part of the program.</summary>
internal sealed class ConfigSelection
{
    /// <summary>Gets the included methods. Each is written as a type and a member.</summary>
    [TomlPropertyName("methods")]
    public List<string>? Methods { get; set; }

    [TomlPropertyName("types")]
    public List<string>? Types { get; set; }

    /// <summary>Gets the full names of the methods the build may ship readable beside the engine's copy.</summary>
    [TomlPropertyName("accept-readable")]
    public List<string>? AcceptReadable { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
