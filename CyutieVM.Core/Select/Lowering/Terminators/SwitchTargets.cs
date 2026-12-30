using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Select.Lowering.Terminators;

internal sealed record SwitchTargets(IReadOnlyList<Block> CaseTargets, Block DefaultTarget);
