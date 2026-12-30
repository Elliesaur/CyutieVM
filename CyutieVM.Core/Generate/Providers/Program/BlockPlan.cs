using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering.Terminators;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
/// Contains everything that determines how one block is emitted. It is checked before any value is written.
/// </summary>
internal sealed record BlockPlan(
    IReadOnlyDictionary<EClassId, ENode> Choices,
    ConditionalTerminator? Conditional,
    SwitchTerminator? Switch,
    List<(SsaValue Value, EClassId Class)> Outputs,
    IReadOnlyList<ENode> BodySchedule,
    IReadOnlyList<ENode> ConditionSchedule,
    bool ConditionCompareShared,
    ENode? SharedConditionNode,
    IReadOnlyList<ENode> AllNodes,
    IReadOnlyDictionary<ENode, byte> Registers,
    IReadOnlyDictionary<ENode, int> SpillSlots);
