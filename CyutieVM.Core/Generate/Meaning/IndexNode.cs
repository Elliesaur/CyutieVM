using Echo.Graphing;

namespace CyutieVM.Core.Generate.Meaning;

internal sealed class IndexNode : INode
{
    public IndexNode(int index)
    {
        Index = index;
    }

    public int Index { get; }

    public List<IEdge> Incoming { get; } = [];

    public List<IEdge> Outgoing { get; } = [];

    public int InDegree => Incoming.Count;

    public int OutDegree => Outgoing.Count;

    public IEnumerable<IEdge> GetIncomingEdges()
    {
        return Incoming;
    }

    public IEnumerable<IEdge> GetOutgoingEdges()
    {
        return Outgoing;
    }

    public IEnumerable<INode> GetPredecessors()
    {
        return Incoming.Select(edge => edge.Origin);
    }

    public IEnumerable<INode> GetSuccessors()
    {
        return Outgoing.Select(edge => edge.Target);
    }

    public bool HasPredecessor(INode node)
    {
        return Incoming.Any(edge => ReferenceEquals(edge.Origin, node));
    }

    public bool HasSuccessor(INode node)
    {
        return Outgoing.Any(edge => ReferenceEquals(edge.Target, node));
    }
}
