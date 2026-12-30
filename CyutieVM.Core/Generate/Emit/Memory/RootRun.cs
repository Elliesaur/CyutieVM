using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Memory;

internal sealed class RootRun
{
    public required LifetimeClass Lifetime { get; init; }

    /// <summary>Gets the first position of the run as the innermost engine counts it.</summary>
    public required long From { get; init; }

    /// <summary>Gets the first position past the run.</summary>
    public required long To { get; init; }

    /// <summary>Gets whether every entry keeps its own copy of the run.</summary>
    public required bool Owned { get; init; }

    /// <summary>Gets the records of a run that is read only up to the end of the running record.</summary>
    public RunningRecord? Running { get; init; }

    /// <summary>Gets the locations of a run that is read only as far as it is allocated.</summary>
    public AllocatedSpan? Allocated { get; init; }

    /// <summary>Gets the record with a field for how far the run is written. Only that much is read.</summary>
    public RunningRecord? PointedBy { get; init; }
}
