using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>One method as runs of scheduled nodes.</summary>
internal sealed class LiftedMethod
{
    /// <summary>Gets this method's position in the program list.</summary>
    public required int Id { get; init; }

    /// <summary>Gets the runs in the order control falls through them.</summary>
    public required IReadOnlyList<LiftedStretch> Stretches { get; init; }

    /// <summary>Gets the regions around this method's runs from the innermost out.</summary>
    public IReadOnlyList<LiftedRegion> Regions { get; init; } = [];

    /// <summary>Gets the slots for which every version of this method keeps one home.</summary>
    public IReadOnlySet<SsaVariable> Homed { get; init; } = new HashSet<SsaVariable>();

    /// <summary>Gets the ones of <see cref="Homed" /> that the method clears before anything else runs.</summary>
    public IReadOnlySet<SsaVariable> StartingEmpty { get; init; } = new HashSet<SsaVariable>();

    /// <summary>
    ///     Gets the locals that contain a struct. They live in memory and have no value to copy at a merge.
    /// </summary>
    public IReadOnlySet<SsaVariable> Structs { get; init; } = new HashSet<SsaVariable>();

    /// <summary>Gets how many cells the frame region at each offset contains.</summary>
    public IReadOnlyDictionary<int, int> RegionCells { get; init; } = new Dictionary<int, int>();

    /// <summary>Gets the offsets of the frame cells that hold locals.</summary>
    public IReadOnlyList<int> ZeroInitializedCells { get; init; } = [];

    /// <summary>Gets how many arguments a caller passes this method.</summary>
    public required int Receives { get; init; }

    /// <summary>Gets a flag for each argument telling whether the host owns its value.</summary>
    public IReadOnlyList<bool> HostArguments { get; init; } = [];

    /// <summary>Gets whether the host reads the result as an object and binds a holder to it.</summary>
    public bool ReturnsHostObject { get; init; }

    /// <summary>Gets the name of the method this was lifted from or <c>null</c> if no caller supplied one.</summary>
    public string? Named { get; init; }

    /// <summary>Gets the faults that every raise and fault receiver refers to.</summary>
    public required FaultChains Faults { get; init; }

    public bool IsEntry { get; init; }

    public bool Suspends { get; init; }

    /// <summary>Gets whether the host enters this method to resume a suspended activation.</summary>
    public bool Resumes { get; init; }

    /// <summary>Gets the cells of the state machine the method runs or <c>null</c> if it runs none.</summary>
    public MachineCells? Machine { get; init; }

    public bool IsTypeInitializer { get; init; }

    public required IHostCallReader HostCalls { get; init; }
}
