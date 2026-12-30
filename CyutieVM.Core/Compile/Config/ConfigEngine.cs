using Tomlyn.Serialization;

namespace CyutieVM.Core.Compile.Config;

internal sealed class ConfigEngine
{
    /// <summary>Gets whether the instruction set is chosen from the build seed or is the default.</summary>
    [TomlPropertyName("instruction-set")]
    public string? InstructionSet { get; set; }

    /// <summary>Gets how a level's host encodes what it reads.</summary>
    [TomlPropertyName("nesting")]
    public string? Nesting { get; set; }

    /// <summary>Gets how many shapes a variant contains.</summary>
    [TomlPropertyName("variant")]
    public int? Variant { get; set; }

    /// <summary>Gets whether the artifact rewrites itself as it runs.</summary>
    [TomlPropertyName("metamorphic")]
    public bool? Metamorphic { get; set; }

    [TomlPropertyName("names")]
    public string? Names { get; set; }

    /// <summary>Gets how the artifact responds to an instrumented run.</summary>
    [TomlPropertyName("instrumentation")]
    public string? Instrumentation { get; set; }

    /// <summary>Gets how many patterns a build learns from the programs it keeps as records.</summary>
    [TomlPropertyName("fusion-positions")]
    public int? LearnedPatterns { get; set; }

    /// <summary>Gets whether a draw favours protection, loop speed or each where it matters.</summary>
    [TomlPropertyName("priority")]
    public string? Priority { get; set; }

    /// <summary>Gets the form names that may be chosen for each requirement.</summary>
    [TomlPropertyName("permitted-forms")]
    public Dictionary<string, List<string>>? PermittedForms { get; set; }

    /// <summary>Gets the forms fixed per engine of a stack by the engine's number.</summary>
    [TomlPropertyName("levels")]
    public Dictionary<string, Dictionary<string, string>>? Levels { get; set; }

    [TomlPropertyName("description")]
    public string? Description { get; set; }

    [TomlPropertyName("opcode-set")]
    public ConfigOpcodeSet? OpcodeSet { get; set; }

    [TomlExtensionData]
    public Dictionary<string, object> Unknown { get; } = [];
}
