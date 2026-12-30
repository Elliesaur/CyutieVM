using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>The value read by a stretch's exit.</summary>
internal abstract record ExitValue
{
    /// <summary>A value computed by a class of this run.</summary>
    internal sealed record Local(EClassId Class) : ExitValue;

    /// <summary>Another run defines the value and this one neither computes it nor receives it.</summary>
    internal sealed record Arriving(SsaValue Value) : ExitValue;
}
