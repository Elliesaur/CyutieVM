using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents what a secret guards and the cost of guessing it.</summary>
internal sealed class ConfigSecret
{
    /// <summary>Gets the method whose code the secret guards.</summary>
    [TomlPropertyName("guards")]
    public string? Guards { get; set; }

    /// <summary>Gets the method whose calls derive the key from a candidate.</summary>
    [TomlPropertyName("unlocks")]
    public string? Unlocks { get; set; }

    /// <summary>Gets how many rounds each guessed candidate costs.</summary>
    [TomlPropertyName("rounds")]
    public int? Rounds { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
