namespace CyutieVM.Core.Generate.Lift;

internal sealed class MethodRegions
{
    /// <summary>Gets the regions. Each is identified by the run where its receiver or pending run begins.</summary>
    public required IReadOnlyList<LiftedRegion> Regions { get; init; }

    /// <summary>Maps a receiver run to the fault it accepts.</summary>
    public required IReadOnlyDictionary<int, int> Accepting { get; init; }

    /// <summary>Maps each run to the innermost region around it.</summary>
    public required IReadOnlyDictionary<int, int> EnclosingRegions { get; init; }

    /// <summary>Gets the region of each pending run in pending order.</summary>
    public required IReadOnlyList<int> PendingRegions { get; init; }

    public required IReadOnlySet<int> Filtering { get; init; }
}
