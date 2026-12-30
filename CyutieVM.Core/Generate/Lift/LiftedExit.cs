using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>The one way a stretch of a lifted method ends.</summary>
internal abstract record LiftedExit
{
    internal sealed record Completes(EClassId? Value) : LiftedExit;

    /// <summary>
    ///     The stretch raises a fault of the program's own. It is identified by a position in this build's fault
    ///     chains.
    /// </summary>
    internal sealed record Raises(int? Named, EClassId? Thrown) : LiftedExit;

    internal sealed record Goes(int Stretch) : LiftedExit;

    internal sealed record Branches(ExitValue Condition, int WhenSet, int WhenClear) : LiftedExit;

    internal sealed record Chooses(ExitValue Index, IReadOnlyList<int> Cases, int Otherwise) : LiftedExit;

    /// <summary>The stretch ends the run that one region's activation is waiting for.</summary>
    internal sealed record Leaves(int Region, IReadOnlyList<int> Returns) : LiftedExit;
}
