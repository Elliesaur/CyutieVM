using AsmResolver.PE.DotNet.Cil;
using Echo.Ast;
using Echo.ControlFlow;
using Echo.ControlFlow.Analysis.Domination;

namespace CyutieVM.Core.Front.ControlFlow;

/// <summary>The dominator tree and dominance frontiers of one method's blocks.</summary>
internal sealed class BlockDominators
{
    private readonly IReadOnlyDictionary<Block, List<Block>> _children;
    private readonly IReadOnlyDictionary<Block, IReadOnlyList<Block>> _frontiers;
    private readonly IReadOnlyDictionary<Block, Block> _parents;

    private BlockDominators(
        Block root,
        IReadOnlyDictionary<Block, Block> parents,
        IReadOnlyDictionary<Block, List<Block>> children,
        IReadOnlyDictionary<Block, IReadOnlyList<Block>> frontiers)
    {
        Root = root;
        _parents = parents;
        _children = children;
        _frontiers = frontiers;
    }

    public Block Root { get; }

    public static BlockDominators Build(
        IReadOnlyList<Block> blocks,
        Block entry,
        IReadOnlyList<(Block From, Block To)> handlerEdges)
    {
        var successors = blocks.ToDictionary(block => block, block => block.Successors.ToList());
        foreach (var (from, to) in handlerEdges)
            if (!successors[from].Contains(to))
                successors[from].Add(to);

        var owners = blocks.ToDictionary(block => block.Node);

        // The extra node stands for the call to give the entry two predecessors when a loop starts there.
        var start = new ControlFlowNode<Statement<CilInstruction>>(-1L);
        var tree = DominatorTree<Statement<CilInstruction>>.FromGraph(
            start,
            node => ReferenceEquals(node, start)
                ? new[] { entry.Node }
                : successors[owners[node]].Select(next => next.Node));

        var parents = new Dictionary<Block, Block>(blocks.Count);
        var children = blocks.ToDictionary(block => block, _ => new List<Block>());
        foreach (var block in blocks)
        {
            var parent = entry;
            if (!ReferenceEquals(block, entry) && tree.TryGetNode(block.Node, out var treeNode))
                parent = owners[treeNode.Parent!.OriginalNode];

            parents[block] = parent;
            if (!ReferenceEquals(block, entry))
                children[parent].Add(block);
        }

        var position = new Dictionary<Block, int>(blocks.Count);
        for (var i = 0; i < blocks.Count; i++)
            position[blocks[i]] = i;

        var frontiers = new Dictionary<Block, IReadOnlyList<Block>>(blocks.Count);
        foreach (var block in blocks)
        {
            if (!tree.TryGetNode(block.Node, out _))
                continue;
            frontiers[block] = tree.GetDominanceFrontier(block.Node)
                .Select(node => owners[node])
                .Where(member => !ReferenceEquals(member, entry) || !ReferenceEquals(block, entry))
                .OrderBy(member => position[member])
                .ToList();
        }

        return new BlockDominators(entry, parents, children, frontiers);
    }

    public bool Dominates(Block a, Block b)
    {
        var runner = b;
        while (true)
        {
            if (ReferenceEquals(runner, a))
                return true;
            var up = _parents[runner];
            if (ReferenceEquals(up, runner))
                return false;
            runner = up;
        }
    }

    /// <summary>Gets the immediate dominator of <paramref name="b" />. The root is its own dominator.</summary>
    public Block ImmediateDominator(Block b)
    {
        return _parents[b];
    }

    public IReadOnlyList<Block> Children(Block b)
    {
        return _children.TryGetValue(b, out var children) ? children : [];
    }

    /// <summary>Gets the dominance frontier of <paramref name="b" />.</summary>
    public IReadOnlyList<Block> DominanceFrontier(Block b)
    {
        return _frontiers.TryGetValue(b, out var frontier) ? frontier : [];
    }
}
