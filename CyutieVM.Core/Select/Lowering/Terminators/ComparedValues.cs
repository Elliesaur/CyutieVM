using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Lowering.Terminators;

internal sealed record ComparedValues(
    BranchSense Sense,
    EClassId Left,
    EClassId Right,
    EClassId Comparison);
