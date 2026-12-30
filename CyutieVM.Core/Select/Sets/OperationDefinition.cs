using CyutieVM.Core.EGraph;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Sets;

internal sealed record OperationDefinition(
    string Name,
    OperationGroup Group,
    OperationRole Roles,
    Func<EGraph.EGraph, EClassId, EClassId, EClassId> Build,
    Func<ulong, ulong, ulong> Apply)
{
    public Term? Term { get; init; }

    public FusedRun? FusedRun { get; init; }

    public BranchSense TransfersOn { get; init; } = BranchSense.Never;

    public FlagRule Flags { get; init; } = FlagRule.None;

    public Func<ulong, ulong, bool>? Traps { get; init; }

    public SynthesizedFault Fault { get; init; }

    public bool Computes => Group is not (OperationGroup.Conditional or OperationGroup.External);
}
