namespace CyutieVM.Core.Select.Sets;

/// <summary>Describes how a set's own jumps decide one sense.</summary>
internal sealed record BranchPlan(IReadOnlyList<BranchStep> Steps, BranchArm Fall);
