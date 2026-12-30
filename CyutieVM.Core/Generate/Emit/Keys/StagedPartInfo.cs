namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>One part sealed by a build's secret.</summary>
internal sealed class StagedPartInfo
{
    /// <summary>Gets the part of the outermost engine's Readiness form these numbers are staged as.</summary>
    public required int Part { get; init; }

    public required int Program { get; init; }

    /// <summary>Gets the numbers the program uses in first read order.</summary>
    public required IReadOnlyList<long> Numbers { get; init; }
}
