using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Meaning;
using Echo.Graphing.Analysis.Connectivity;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Finds the directly or indirectly recursive methods of a call graph.</summary>
internal static class RecursiveMethods
{
    public static HashSet<MethodDefinition> Find(
        IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> callGraph)
    {
        // A callee without its own entry calls nothing and cannot be on a cycle.
        var methods = callGraph.Keys.ToList();
        var slot = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < methods.Count; at++) slot[methods[at]] = at;

        var graph = new IndexGraph([
            .. methods.Select(method =>
                (IReadOnlyList<int>)[.. callGraph[method].Where(slot.ContainsKey).Select(callee => slot[callee])])
        ]);

        var recursive = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var part in graph.FindStronglyConnectedComponents())
        {
            var first = part.First();
            if (part.Count == 1 && !first.HasSuccessor(first)) continue;

            foreach (var node in part) recursive.Add(methods[((IndexNode)node).Index]);
        }

        return recursive;
    }
}
