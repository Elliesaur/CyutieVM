using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents the settings of the expansion passes.</summary>
internal sealed class ConfigHardening
{
    [TomlPropertyName("enabled")]
    public bool? Enabled { get; set; }

    [TomlPropertyName("budget")]
    public int? Budget { get; set; }

    /// <summary>Gets how many sites mixed boolean arithmetic expands.</summary>
    [TomlPropertyName("mba")]
    public int? Mba { get; set; }

    /// <summary>Gets how many constants are encoded.</summary>
    [TomlPropertyName("constants")]
    public int? Constants { get; set; }

    /// <summary>Gets how many equalities are compared through a digest.</summary>
    [TomlPropertyName("hashed-equality")]
    public int? HashedEquality { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
