using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;

namespace CyutieVM.Core.Select.Instructions;

/// <summary>
///     Orders an extracted graph by its effect edges and keeps a compare next to the jump that reads its flags.
/// </summary>
internal sealed class Scheduler
{
    public IReadOnlyList<ENode> Schedule(Extraction extraction)
    {
        var order = new List<ENode>();
        var visited = new HashSet<EClassId>();

        void Visit(EClassId eclass)
        {
            if (!visited.Add(eclass)) return;
            var node = extraction.Choices[eclass];
            foreach (var child in ChildOrder(node))
                Visit(child);
            order.Add(node);
        }

        Visit(extraction.Root);
        return order;
    }

    public IReadOnlyList<ENode> ScheduleMulti(
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyList<EClassId> roots,
        HashSet<EClassId> visited,
        EClassId? effect)
    {
        var chain = Chain(choices, effect);
        var order = new List<ENode>();

        void Visit(EClassId eclass)
        {
            if (!visited.Add(eclass)) return;
            var node = choices[eclass];
            foreach (var child in chain.Contains(eclass) ? LinkOrder(node) : ChildOrder(node))
                Visit(child);
            order.Add(node);
        }

        foreach (var root in roots)
            Visit(root);
        return order;
    }

    private static HashSet<EClassId> Chain(IReadOnlyDictionary<EClassId, ENode> choices, EClassId? effect)
    {
        HashSet<EClassId> chain = [];
        if (effect is not { } link) return chain;

        while (choices.TryGetValue(link, out var node)
               && node.Op != ENodeOp.Effect
               && node.Children.Length > 0
               && chain.Add(link))
            link = node.Children[^1];

        return chain;
    }

    private static IEnumerable<EClassId> LinkOrder(ENode node)
    {
        yield return node.Children[^1];
        for (var i = 0; i < node.Children.Length - 1; i++)
            yield return node.Children[i];
    }

    private static IEnumerable<EClassId> ChildOrder(ENode node)
    {
        if (node.Op == ENodeOp.SelectOnCompare && node.Children.Length == 4)
            return [node.Children[1], node.Children[2], node.Children[3], node.Children[0]];
        return node.Children;
    }
}
