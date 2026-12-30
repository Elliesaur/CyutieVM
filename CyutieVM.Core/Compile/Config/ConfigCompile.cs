using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents compile settings that do not change the output.</summary>
internal sealed class ConfigCompile
{
    [TomlPropertyName("threads")]
    public int? Threads { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
