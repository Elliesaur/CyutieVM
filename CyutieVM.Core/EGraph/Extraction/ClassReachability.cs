namespace CyutieVM.Core.EGraph.Extraction;

internal sealed class ClassReachability
{
    private readonly IReadOnlyDictionary<EClassId, int> _component;

    private ClassReachability(IReadOnlyDictionary<EClassId, int> component)
    {
        _component = component;
    }

    public static ClassReachability Compute(EGraph graph)
    {
        var classes = graph.Classes();
        Dictionary<EClassId, int> index = [];
        List<EClassId> ids = [];

        foreach (var (cid, nodes) in classes)
        {
            Register(cid, index, ids);
            foreach (var node in nodes)
            foreach (var child in node.Children)
                Register(graph.Find(child), index, ids);
        }

        List<List<int>> edges = [];
        for (var i = 0; i < ids.Count; i++)
            edges.Add([]);

        foreach (var (cid, nodes) in classes)
        {
            var from = index[cid];
            foreach (var node in nodes)
            foreach (var child in node.Children)
                edges[from].Add(index[graph.Find(child)]);
        }

        return new ClassReachability(Components(ids, edges));
    }

    /// <summary>Determines whether choosing the node for the class cannot create a cycle.</summary>
    public bool IsAdmissible(ENode node, EClassId cid, EGraph graph)
    {
        if (!_component.TryGetValue(cid, out var own)) return false;

        foreach (var child in node.Children)
            if (!_component.TryGetValue(graph.Find(child), out var other) || other == own)
                return false;

        return true;
    }

    private static void Register(EClassId cid, Dictionary<EClassId, int> index, List<EClassId> ids)
    {
        if (index.ContainsKey(cid)) return;
        index[cid] = ids.Count;
        ids.Add(cid);
    }

    private static Dictionary<EClassId, int> Components(List<EClassId> ids, List<List<int>> edges)
    {
        var count = ids.Count;
        var number = new int[count];
        var low = new int[count];
        var component = new int[count];
        var onStack = new bool[count];

        Stack<int> pending = new();
        Stack<(int Vertex, int Next)> work = new();
        var next = 1;
        var components = 0;

        for (var root = 0; root < count; root++)
        {
            if (number[root] != 0) continue;
            work.Push((root, 0));

            while (work.Count > 0)
            {
                var (vertex, cursor) = work.Pop();
                if (cursor == 0)
                {
                    number[vertex] = low[vertex] = next++;
                    pending.Push(vertex);
                    onStack[vertex] = true;
                }

                var descended = false;
                var children = edges[vertex];
                while (cursor < children.Count)
                {
                    var child = children[cursor];
                    cursor++;
                    if (number[child] == 0)
                    {
                        work.Push((vertex, cursor));
                        work.Push((child, 0));
                        descended = true;
                        break;
                    }

                    if (onStack[child] && number[child] < low[vertex]) low[vertex] = number[child];
                }

                if (descended) continue;

                if (low[vertex] == number[vertex])
                {
                    int popped;
                    do
                    {
                        popped = pending.Pop();
                        onStack[popped] = false;
                        component[popped] = components;
                    } while (popped != vertex);

                    components++;
                }

                if (work.Count == 0) continue;
                var parent = work.Peek().Vertex;
                if (low[vertex] < low[parent]) low[parent] = low[vertex];
            }
        }

        Dictionary<EClassId, int> result = [];
        for (var i = 0; i < count; i++)
            result[ids[i]] = component[i];
        return result;
    }
}
