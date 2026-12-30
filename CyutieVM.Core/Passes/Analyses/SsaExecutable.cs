using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class SsaExecutable
{
    private readonly HashSet<Block> _blocks = [];
    private readonly HashSet<(Block From, Block To)> _edges = [];

    public bool IsExecutable(Block block)
    {
        return _blocks.Contains(block);
    }

    public bool IsExecutable(Block from, Block to)
    {
        return _edges.Contains((from, to));
    }

    internal bool AddBlock(Block block)
    {
        return _blocks.Add(block);
    }

    internal bool AddEdge(Block from, Block to)
    {
        return _edges.Add((from, to));
    }
}
