using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Drive;

/// <summary>The programs one drive writes an engine for and the seed it is chosen from.</summary>
internal sealed class DriveRequest
{
    /// <summary>Gets the name of the written assembly and of its engine's namespace.</summary>
    public required string Name { get; init; }

    public required IReadOnlyList<MeaningProgram> Programs { get; init; }

    /// <summary>Gets the seed of the description and every key.</summary>
    public required ulong Seed { get; init; }

    /// <summary>Gets the number of slots in the variant.</summary>
    public int Variant { get; init; } = 1;

    /// <summary>Gets the number of rounds in one key derivation.</summary>
    public int WorkFactor { get; init; } = 1;
}
