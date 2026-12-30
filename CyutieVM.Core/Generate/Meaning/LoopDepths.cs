using Echo.Graphing.Analysis.Connectivity;

namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Computes loop nesting for operations and finds the programs that run inside a loop.</summary>
internal static class LoopDepths
{
    /// <summary>
    ///     Returns the loop depth of each operation. Zero means control never returns to it within one activation.
    /// </summary>
    public static int[] Of(MeaningProgram program)
    {
        var graph = new IndexGraph(program.Following());
        var depth = new int[graph.Nodes.Count];
        Nest(graph, [.. graph.Nodes], depth);

        return depth;
    }

    /// <summary>
    ///     Returns the programs that may run more than once per host entry. They are invoked in a loop, entered by a
    ///     stand-in or resumption, recursive or invoked by one of these.
    /// </summary>
    public static IReadOnlySet<int> Repeated(IEnumerable<MeaningProgram> programs)
    {
        var all = programs.ToList();
        var known = all.Select(program => program.Id).ToHashSet();
        var calls = all.ToDictionary(program => program.Id, _ => new List<int>());
        HashSet<int> repeated = [];
        foreach (var program in all)
        {
            var depth = Of(program);
            for (var at = 0; at < program.Operations.Count; at++)
            {
                var operation = program.Operations[at];
                if (operation is { Effect: MeaningEffect.Invoke, Callee: { } callee } && known.Contains(callee))
                {
                    calls[program.Id].Add(callee);
                    if (depth[at] > 0) repeated.Add(callee);
                }

                if (operation.Enters is { } entered && known.Contains(entered))
                {
                    calls[program.Id].Add(entered);
                    repeated.Add(entered);
                }

                if (operation.Resumption is { } resumed && known.Contains(resumed)) repeated.Add(resumed);
            }
        }

        var ids = all.Select(program => program.Id).ToList();
        var slot = new Dictionary<int, int>();
        for (var at = 0; at < ids.Count; at++) slot[ids[at]] = at;

        var graph = new IndexGraph([.. ids.Select(id => (IReadOnlyList<int>)[.. calls[id].Select(callee => slot[callee])])]);
        foreach (var recursion in Loops(graph, null))
        foreach (var node in recursion)
            repeated.Add(ids[node.Index]);

        Queue<int> pending = new(repeated);
        while (pending.Count > 0)
            foreach (var callee in calls[pending.Dequeue()])
                if (repeated.Add(callee))
                    pending.Enqueue(callee);

        return repeated;
    }

    private static void Nest(IndexGraph graph, HashSet<IndexNode> scope, int[] depth)
    {
        foreach (var loop in Loops(graph, scope))
        {
            foreach (var node in loop) depth[node.Index]++;

            // Removing the loop's entry nodes breaks it. Any cycle left is an inner loop.
            var entries = loop
                .Where(node => node.Index == 0 || node.GetPredecessors().Any(other => !loop.Contains((IndexNode)other)))
                .ToHashSet();
            if (entries.Count == 0) entries.Add(loop.MinBy(node => node.Index)!);

            loop.ExceptWith(entries);
            Nest(graph, loop, depth);
        }
    }

    private static IEnumerable<HashSet<IndexNode>> Loops(IndexGraph graph, HashSet<IndexNode>? scope)
    {
        var parts = scope is null
            ? graph.FindStronglyConnectedComponents()
            : graph.FindStronglyConnectedComponents(node => scope.Contains((IndexNode)node));

        return parts
            .Select(part => part.Cast<IndexNode>().ToHashSet())
            .Where(part => part.Count > 1 || part.Single().HasSuccessor(part.Single()));
    }
}
