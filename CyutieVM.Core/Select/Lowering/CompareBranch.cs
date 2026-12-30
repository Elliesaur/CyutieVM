using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Lowering;

internal sealed record CompareBranch(
    EClassId Compare,
    bool TakenWhenTrue,
    ICilLabel Target,
    CilInstruction Branch);
