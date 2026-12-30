using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Drive;

/// <summary>One test of a written engine.</summary>
internal sealed class EngineProbe
{
    public required string Name { get; init; }

    public required string Purpose { get; init; }

    /// <summary>Gets the programs with the entry first.</summary>
    public required IReadOnlyList<MeaningProgram> Programs { get; init; }

    public required IReadOnlyList<ulong> Inputs { get; init; }

    public required ulong ExpectedValue { get; init; }

    public bool HasEscapingFault { get; init; }

    /// <summary>Gets the value a named defect would return or <c>null</c> if none is named.</summary>
    public ulong? DefectValue { get; init; }

    public string? DefectMeaning { get; init; }

    public bool IsResumed { get; init; }

    /// <summary>Gets how many times the host enters, resumes and reads a completion.</summary>
    public int RepeatCount { get; init; } = 1;

    /// <summary>Gets the status a correct completion reports or <c>null</c> if the probe reads none.</summary>
    public int? Status { get; init; }

    /// <summary>Gets the reason the drive declines these programs or <c>null</c> if it writes them.</summary>
    public string? RefusalReason { get; init; }
}
