using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Registers;

internal sealed class RegisterAllocation
{
    public required IReadOnlyDictionary<ENode, byte> Registers { get; init; }

    public IReadOnlyDictionary<ENode, int> SpillSlots { get; init; } = new Dictionary<ENode, int>();

    /// <summary>Gets the save slot of each register value that is live across a call.</summary>
    public IReadOnlyDictionary<ENode, int> PreserveSlots { get; init; } = new Dictionary<ENode, int>();

    public IReadOnlyDictionary<ENode, IReadOnlyList<ENode>> SavesAtCall { get; init; } =
        new Dictionary<ENode, IReadOnlyList<ENode>>();
}
