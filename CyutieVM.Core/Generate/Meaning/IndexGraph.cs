using Echo.Graphing;

namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Presents a graph given as successor lists over node indices to Echo's graph analyses.</summary>
internal sealed class IndexGraph : IGraph
{
    private readonly IndexNode[] _nodes;

    public IndexGraph(IReadOnlyList<IReadOnlyList<int>> following)
    {
        _nodes = new IndexNode[following.Count];
        for (var at = 0; at < _nodes.Length; at++) _nodes[at] = new IndexNode(at);

        for (var at = 0; at < _nodes.Length; at++)
            foreach (var next in following[at].Distinct())
            {
                var edge = new Edge(_nodes[at], _nodes[next]);
                _nodes[at].Outgoing.Add(edge);
                _nodes[next].Incoming.Add(edge);
            }
    }

    public IReadOnlyList<IndexNode> Nodes => _nodes;

    public IEnumerable<INode> GetNodes()
    {
        return _nodes;
    }

    public IEnumerable<ISubGraph> GetSubGraphs()
    {
        return [];
    }

    public IEnumerable<IEdge> GetEdges()
    {
        return _nodes.SelectMany(node => node.Outgoing);
    }
}
