using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Sets;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Represents the inputs of one level's interpreter compile.</summary>
internal sealed record InterpreterRequest
{
    public required KeySchedule Keys { get; init; }

    public required bool Protect { get; init; }

    /// <summary>Gets the description of the set the program this member reads was chosen from.</summary>
    public required EngineDescription Reads { get; init; }

    /// <summary>Gets the engine contained in the artifact and in each level's program.</summary>
    public required EngineChoice ContainedEngine { get; init; }

    /// <summary>Gets the requirements the set this member is written in must meet.</summary>
    public IReadOnlyList<string>? Require { get; init; }

    /// <summary>Gets how a level's host encodes what it reads.</summary>
    public NestingMode Nesting { get; init; } = NestingMode.Forwarded;

    /// <summary>Gets the run the container this member reads was written under.</summary>
    public Reading? ReadsUnder { get; init; }

    /// <summary>Gets the run this member's own container is written for.</summary>
    public Reading? WrittenFor { get; init; }

    /// <summary>Gets the path to write this tier's program to as text.</summary>
    public string? DumpTo { get; init; }

    /// <summary>Gets the fused runs of the build. The sets of all tiers must share them.</summary>
    public FusionPlan? Fusion { get; init; }
}
