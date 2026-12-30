using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Lowering.Terminators;

internal sealed record SwitchTerminator(SsaValue Index, IReadOnlyList<Block> CaseTargets, Block DefaultTarget);
