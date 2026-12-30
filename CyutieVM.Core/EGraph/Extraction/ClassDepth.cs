namespace CyutieVM.Core.EGraph.Extraction;

/// <summary>Finds the fewest levels of e-nodes that build each e-class from leaves.</summary>
internal static class ClassDepth
{
    /// <summary>Classes that cannot be built from leaves are absent from the result.</summary>
    public static IReadOnlyDictionary<EClassId, int> Compute(EGraph graph)
    {
        var classes = graph.Classes();
        Dictionary<EClassId, int> depth = [];

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (cid, nodes) in classes)
            foreach (var node in nodes)
            {
                var deepest = -1;
                var derivable = true;
                foreach (var child in node.Children)
                {
                    if (!depth.TryGetValue(graph.Find(child), out var d))
                    {
                        derivable = false;
                        break;
                    }

                    if (d > deepest) deepest = d;
                }

                if (!derivable) continue;

                var candidate = deepest + 1;
                if (depth.TryGetValue(cid, out var current) && current <= candidate) continue;
                depth[cid] = candidate;
                changed = true;
            }
        }

        return depth;
    }
}
