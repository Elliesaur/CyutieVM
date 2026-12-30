using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>The slots each block may still read when it is entered.</summary>
internal sealed class SlotLiveness
{
    private readonly Dictionary<Block, HashSet<SsaVariable>> _entering = [];

    private SlotLiveness()
    {
    }

    public static SlotLiveness Of(
        EchoCfg cfg,
        IReadOnlyDictionary<Block, IReadOnlySet<SsaVariable>> readFirst,
        IReadOnlyDictionary<Block, IReadOnlySet<SsaVariable>> written)
    {
        var liveness = new SlotLiveness();
        foreach (var block in cfg.Blocks) liveness._entering[block] = [.. readFirst[block]];

        var faulting = cfg.HandlerEdges.ToLookup(edge => edge.From, edge => edge.To);
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var block in cfg.Blocks.Reverse())
            {
                var entering = liveness._entering[block];
                var known = entering.Count;
                foreach (var successor in block.Successors)
                    entering.UnionWith(liveness._entering[successor].Where(slot => !written[block].Contains(slot)));

                // A fault can leave a block before any of its writes.
                foreach (var handler in faulting[block]) entering.UnionWith(liveness._entering[handler]);

                changed |= entering.Count != known;
            }
        }

        return liveness;
    }

    /// <summary>Determines whether a slot may be read before it is written once a block is entered.</summary>
    public bool Enters(Block block, SsaVariable slot)
    {
        return _entering[block].Contains(slot);
    }
}
