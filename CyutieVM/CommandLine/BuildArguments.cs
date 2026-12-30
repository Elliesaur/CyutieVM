using CyutieVM.Core;
using CyutieVM.Core.Compile.Config;

namespace CyutieVM.CommandLine;

internal sealed class BuildArguments
{
    public required string InputPath { get; init; }

    /// <summary><c>null</c> means the assembly is only measured.</summary>
    public string? OutputPath { get; set; }

    public string? RecipePath { get; set; }

    public EngineConfig? Config { get; set; }

    /// <summary>Gets or sets the options that need nothing from the assembly.</summary>
    public CompileOptions Options { get; set; } = new();

    public IReadOnlyList<string>? Types { get; set; }

    public IReadOnlyList<string>? Methods { get; set; }

    /// <summary>Each entry is written as <c>Type.Method=level</c>.</summary>
    public IReadOnlyList<string> Placements { get; set; } = [];

    /// <summary><c>null</c> selects all protections.</summary>
    public string? Protections { get; set; }

    /// <summary>The protections to leave out.</summary>
    public string? Without { get; set; }

    public int Rounds { get; set; } = 1;

    public bool Harden { get; set; } = true;

    public string? Mark { get; set; }

    /// <summary>The nonce in hexadecimal. <c>null</c> picks a random one.</summary>
    public string? Nonce { get; set; }

    public bool UseDevelopmentKeys { get; set; }

    public string? LicencePath { get; set; }

    public string? LicencePassword { get; set; }

    public string? AuthorityPath { get; set; }

    public string? RevocationsPath { get; set; }

    public bool ExplainRefusals { get; set; }

    public IReadOnlyList<string> ExplainedMethods { get; set; } = [];

    public int ReasonLimit { get; set; } = 25;
}
