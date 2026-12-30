using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Select;

internal sealed record LoweredMethod(
    EchoCfg Cfg,
    SsaContext Ssa,
    IReadOnlyDictionary<Block, BlockCode> BlockCodes,
    IReadOnlyList<Block> Order,
    IReadOnlyDictionary<int, int>? RegionCells = null)
{
    /// <summary>Gets the frame offsets of the locals that must start as zero.</summary>
    public IReadOnlyList<int> ZeroInitializedCells { get; init; } = [];
}
