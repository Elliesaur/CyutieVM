using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Phi;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>One scheduled run of a lifted method and its exit.</summary>
internal sealed class LiftedStretch
{
    public IReadOnlyList<ENode> Schedule { get; init; } = [];

    /// <summary>Gets the node extraction chose for each class.</summary>
    public IReadOnlyDictionary<EClassId, ENode> Choices { get; init; } = new Dictionary<EClassId, ENode>();

    /// <summary>Gets the graph used to canonicalize a child's class.</summary>
    public EGraph.EGraph? Graph { get; init; }

    /// <summary>Maps each value defined by another run to the leaf that represents it here.</summary>
    public IReadOnlyDictionary<SsaValue, EClassId> Arrives { get; init; } =
        new Dictionary<SsaValue, EClassId>();

    /// <summary>Maps each value this run defines for another run to the class that defines it.</summary>
    public IReadOnlyDictionary<SsaValue, EClassId> Leaves { get; init; } =
        new Dictionary<SsaValue, EClassId>();

    /// <summary>Maps each location this run's region keeps for its receiver to the value that reaches it.</summary>
    public IReadOnlyDictionary<SsaValue, SsaValue?> Preserved { get; init; } =
        new Dictionary<SsaValue, SsaValue?>();

    public IReadOnlyList<PhiCopy> Copies { get; init; } = [];

    public required LiftedExit Exit { get; init; }

    /// <summary>
    ///     Gets the fault the receiver at the head of this run accepts or <c>null</c> if there is no receiver.
    /// </summary>
    public int? Accepting { get; init; }

    /// <summary>Gets the run whose head accepts a fault raised in this one or <c>null</c> if none does.</summary>
    public int? Accepted { get; init; }

    public int? EnclosingRegion { get; init; }

    /// <summary>Gets the region this run enters and the position it returns to.</summary>
    public (int Region, int Token)? Resumes { get; init; }

    /// <summary>
    ///     Gets whether this run belongs to a filter. Its end is a verdict and a fault in it returns false.
    /// </summary>
    public bool Filtering { get; init; }
}
