namespace CyutieVM.Core.Select.Sets;

/// <summary>Defines the limits on fusing runs and learning patterns.</summary>
internal sealed record FusionLimits
{
    public static FusionLimits Default { get; } = new();

    public static FusionLimits None { get; } = new() { ReservedPositions = 0, LearnedPatterns = 0 };

    public int MostInstructionsFused { get; init; } = 3;

    public int FewestOccurrences { get; init; } = 256;

    public int ReservedPositions { get; init; } = 1;

    public int LearnedPatterns { get; init; } = 16;

    /// <summary>Gets the most operations one learned pattern may run.</summary>
    public int MostOperationsLearned { get; init; } = 6;

    /// <summary>Gets a value indicating whether a fused operation may write more than one place.</summary>
    public bool PacksSeveralOperations { get; init; }
}
