using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>Maps the blocks and edges of one method to runs.</summary>
internal sealed class LiftedEdges
{
    private readonly IReadOnlyDictionary<(Block From, Block To), int> _copying;
    private readonly IReadOnlyDictionary<(Block From, Block To), int> _leaving;
    private readonly IReadOnlyDictionary<Block, int> _positions;

    public LiftedEdges(
        IReadOnlyDictionary<Block, int> positions,
        IReadOnlyDictionary<(Block From, Block To), int> copying,
        IReadOnlyDictionary<(Block From, Block To), int> leaving)
    {
        _positions = positions;
        _copying = copying;
        _leaving = leaving;
    }

    public int Of(Block block)
    {
        return _positions.TryGetValue(block, out var position)
            ? position
            : throw new MeaningLiftRefusal("A destination is a block the method's own order does not hold.");
    }

    /// <summary>Returns which run control reaches by the edge from one block to another.</summary>
    public int Across(Block from, Block to)
    {
        if (_leaving.TryGetValue((from, to), out var leaving)) return leaving;

        return _copying.TryGetValue((from, to), out var copying) ? copying : Of(to);
    }
}
