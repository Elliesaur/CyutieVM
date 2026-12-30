using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

internal sealed class ConfigParserTricks
{
    [TomlPropertyName("use")]
    public List<string>? Use { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
