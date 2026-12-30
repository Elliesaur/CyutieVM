using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ExceptionHandling;
using Echo.Graphing;
using Echo.Graphing.Analysis.Traversal;

namespace CyutieVM.Core.Front.ControlFlow;

/// <summary>Finds the blocks reachable from some blocks or reaching them.</summary>
internal static class BlockReachability
{
    public static HashSet<Block> Forward(IEnumerable<Block> roots)
    {
        return Gather(roots, false, null);
    }

    public static HashSet<Block> Forward(IEnumerable<Block> roots, Block excludeFrom, Block excludeTo)
    {
        return Gather(roots, false, edge => !ReferenceEquals(edge.Origin, excludeFrom.Node)
                                            || !ReferenceEquals(edge.Target, excludeTo.Node));
    }

    /// <summary>Finds the blocks from which a jump, a raise or a finally can lead to some blocks.</summary>
    public static HashSet<Block> Backward(EchoCfg cfg, IEnumerable<Block> targets)
    {
        var reached = Gather(targets, true, null);
        int before;
        do
        {
            before = reached.Count;
            foreach (var region in cfg.ExceptionHandlers)
                reached.UnionWith(Gather(FindUnlinked(region, reached), true, null));
        } while (reached.Count > before);

        return reached;
    }

    public static bool ForwardTouches(Block root, IReadOnlySet<Block> blocks)
    {
        return Touches(root, blocks.Contains);
    }

    /// <summary>Reports whether control can get from one block to another. A block reaches itself.</summary>
    public static bool Reaches(Block from, Block to)
    {
        return Touches(from, block => ReferenceEquals(block, to));
    }

    public static IEnumerable<Block> AbnormalRoots(EchoCfg cfg)
    {
        foreach (var region in cfg.ExceptionHandlers)
        foreach (var block in AbnormalRoots(region))
            yield return block;
    }

    /// <summary>Enumerates the handler and filter blocks of one region.</summary>
    public static IEnumerable<Block> AbnormalRoots(EhRegion region)
    {
        foreach (var handler in region.Handlers)
        {
            foreach (var block in handler.HandlerBlocks) yield return block;

            if (handler.FilterBlocks is not { } filterBlocks) continue;

            foreach (var block in filterBlocks) yield return block;
        }
    }

    // The CFG has no edge into a handler and none from a finally to what follows it.
    private static List<Block> FindUnlinked(EhRegion region, HashSet<Block> reached)
    {
        List<Block> found = [];
        if (AbnormalRoots(region).Any(reached.Contains))
        {
            found.AddRange(region.ProtectedBlocks);
            found.AddRange(region.Handlers.SelectMany(handler => handler.FilterBlocks ?? []));
        }

        HashSet<Block> inside = [.. region.ProtectedBlocks];
        if (inside.Any(block => block.Successors.Any(next => reached.Contains(next) && !inside.Contains(next))))
            found.AddRange(region.Handlers.Where(handler => handler.Kind == HandlerKind.Finally)
                .SelectMany(handler => handler.HandlerBlocks));

        return found;
    }

    private static bool Touches(Block root, Func<Block, bool> test)
    {
        var touched = false;
        var traversal = new DepthFirstTraversal();
        traversal.NodeDiscovered += (_, found) =>
        {
            if (!found.ContinueExploring || !test(root.Of(found.NewNode))) return;

            touched = true;
            found.Abort = true;
        };

        traversal.Run(root.Node);

        return touched;
    }

    private static HashSet<Block> Gather(IEnumerable<Block> roots, bool reversed, Func<IEdge, bool>? follow)
    {
        HashSet<Block> reached = [];
        Block? current = null;
        var traversal = new DepthFirstTraversal(reversed) { EdgeFilter = follow };
        traversal.NodeDiscovered += (_, found) =>
        {
            if (found.ContinueExploring) reached.Add(current!.Of(found.NewNode));
        };

        // A root already reached has had everything reachable from it reached too.
        foreach (var root in roots)
        {
            if (reached.Contains(root)) continue;

            current = root;
            traversal.Run(root.Node);
        }

        return reached;
    }
}
