using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

internal sealed class ConfigOpcodeSet
{
    [TomlPropertyName("withheld")]
    public List<string>? Withheld { get; set; }

    /// <summary>Gets the maximum number of positions in a set.</summary>
    [TomlPropertyName("widest")]
    public int? Widest { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
