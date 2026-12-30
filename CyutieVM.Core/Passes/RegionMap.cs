using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;

namespace CyutieVM.Core.Passes;

/// <summary>
///     Maps each block of a method to the protected region, handler body or filter expression that contains it.
/// </summary>
internal sealed class RegionMap
{
    private readonly EchoCfg _cfg;
    private readonly Dictionary<Block, object> _within = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Block> _entries = new(ReferenceEqualityComparer.Instance);

    public RegionMap(EchoCfg cfg)
    {
        _cfg = cfg;

        // Regions are listed outer first. The last write for a block comes from its innermost handler.
        foreach (var region in cfg.ExceptionHandlers)
        foreach (var handler in region.Handlers)
        {
            _entries.Add(handler.HandlerEntry);
            foreach (var block in handler.HandlerBlocks)
                _within[block] = handler.HandlerBlocks;

            if (handler.FilterBlocks is not { } filterBlocks) continue;

            foreach (var block in filterBlocks)
                _within[block] = filterBlocks;

            if (filterBlocks.Count > 0) _entries.Add(filterBlocks[0]);
        }
    }

    /// <summary>
    ///     Determines whether every block lies in the same innermost protected region, handler or filter.
    /// </summary>
    public bool Together(IEnumerable<Block> blocks)
    {
        EhRegion? protecting = null;
        object? within = null;
        var first = true;
        foreach (var block in blocks)
        {
            var region = _cfg.Protecting(block);
            var holder = _within.GetValueOrDefault(block);
            if (first)
            {
                protecting = region;
                within = holder;
                first = false;
            }
            else if (!ReferenceEquals(protecting, region) || !ReferenceEquals(within, holder))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Determines whether the block is the entry of a handler or a filter.</summary>
    public bool IsEntry(Block block)
    {
        return _entries.Contains(block);
    }
}
