namespace CyutieVM.Core.EGraph.Rules;

internal sealed class ReassociateRule : AlgebraicRule
{
    private const int MaxChainLeaves = 128;

    public override string Name => "reassociate";

    public override IEnumerable<RuleMatch> Search(EGraph graph)
    {
        var classes = graph.Classes();
        var matches = new List<RuleMatch>();
        foreach (var (cid, nodes) in classes)
        foreach (var node in nodes)
        {
            if (!CommuteRule.IsCommutative(node.Op) || node.Children.Length != 2) continue;

            var leaves = Flatten(graph, classes, graph.Find(cid), node.Op);
            // CommuteRule already handles a node with fewer than 3 leaves.
            if (leaves is null || leaves.Count < 3) continue;

            leaves.Sort(static (x, y) => x.Value.CompareTo(y.Value));
            var chain = BuildRightLeaning(graph, node.Op, leaves);
            if (graph.Find(chain) != graph.Find(cid))
                matches.Add(Rewrite(cid, chain));
        }

        return matches;
    }

    private static List<EClassId>? Flatten(
        EGraph graph, IReadOnlyDictionary<EClassId, List<ENode>> classes, EClassId root, ENodeOp op)
    {
        var leaves = new List<EClassId>();
        var visited = new HashSet<EClassId>();
        var stack = new Stack<EClassId>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var c = graph.Find(stack.Pop());
            if (!visited.Add(c))
            {
                leaves.Add(c);
                continue;
            }

            var inner = DecomposableNode(classes, graph, c, op);
            if (inner is not { } n)
            {
                leaves.Add(c);
                continue;
            }

            if (leaves.Count + stack.Count >= MaxChainLeaves) return null;
            stack.Push(graph.Find(n.Children[1]));
            stack.Push(graph.Find(n.Children[0]));
        }

        return leaves;
    }

    private static ENode? DecomposableNode(
        IReadOnlyDictionary<EClassId, List<ENode>> classes, EGraph graph, EClassId c, ENodeOp op)
    {
        if (!classes.TryGetValue(c, out var nodes)) return null;
        ENode? best = null;
        (int Lo, int Hi) bestKey = default;
        foreach (var node in nodes)
        {
            if (node.Op != op || node.Children.Length != 2) continue;
            var u = graph.Find(node.Children[0]).Value;
            var v = graph.Find(node.Children[1]).Value;
            (int Lo, int Hi) key = u <= v ? (u, v) : (v, u);
            if (best is null || key.Lo < bestKey.Lo || (key.Lo == bestKey.Lo && key.Hi < bestKey.Hi))
            {
                best = node;
                bestKey = key;
            }
        }

        return best;
    }

    private static EClassId BuildRightLeaning(EGraph graph, ENodeOp op, List<EClassId> sortedLeaves)
    {
        var acc = graph.Find(sortedLeaves[^1]);
        for (var i = sortedLeaves.Count - 2; i >= 0; i--)
            acc = graph.Add(new ENode(op, [graph.Find(sortedLeaves[i]), acc]));
        return acc;
    }
}
