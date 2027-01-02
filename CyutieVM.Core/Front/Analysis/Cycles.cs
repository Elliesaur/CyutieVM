namespace CyutieVM.Core.Front.Analysis;

/// <summary>Finds the nodes of a graph that lie on a cycle.</summary>
internal sealed class Cycles
{
    private const int Unvisited = -1;

    private readonly IReadOnlyList<int>[] _following;
    private readonly int[] _order;
    private readonly int[] _earliest;
    private readonly bool[] _isOpen;
    private readonly bool[] _isCyclic;
    private readonly Stack<int> _open = new();
    private readonly Stack<(int Node, int Edge)> _walk = new();
    private int _visited;

    private Cycles(IReadOnlyList<int>[] following)
    {
        _following = following;
        _order = new int[following.Length];
        _earliest = new int[following.Length];
        _isOpen = new bool[following.Length];
        _isCyclic = new bool[following.Length];
        Array.Fill(_order, Unvisited);
    }

    /// <summary>Returns for each node whether it is on a cycle. Only nodes that a start reaches are searched.</summary>
    public static bool[] Find(IReadOnlyList<int>[] following, IEnumerable<int> starts)
    {
        var cycles = new Cycles(following);
        foreach (var start in starts)
            if (cycles._order[start] == Unvisited)
                cycles.Walk(start);

        return cycles._isCyclic;
    }

    // This is Tarjan's search for strongly connected components with a stack of its own. A long method would overflow
    // the one of the thread.
    private void Walk(int start)
    {
        Enter(start);
        while (_walk.Count > 0)
        {
            var (node, edge) = _walk.Pop();
            if (edge == _following[node].Count)
            {
                Leave(node);

                continue;
            }

            _walk.Push((node, edge + 1));
            var next = _following[node][edge];
            if (next == node) _isCyclic[node] = true;

            if (_order[next] == Unvisited) Enter(next);
            else if (_isOpen[next]) _earliest[node] = Math.Min(_earliest[node], _order[next]);
        }
    }

    private void Enter(int node)
    {
        _order[node] = _earliest[node] = _visited++;
        _isOpen[node] = true;
        _open.Push(node);
        _walk.Push((node, 0));
    }

    private void Leave(int node)
    {
        if (_walk.TryPeek(out var from)) _earliest[from.Node] = Math.Min(_earliest[from.Node], _earliest[node]);
        if (_earliest[node] != _order[node]) return;

        var isAlone = _open.Peek() == node;
        int member;
        do
        {
            member = _open.Pop();
            _isOpen[member] = false;
            _isCyclic[member] |= !isAlone;
        }
        while (member != node);
    }
}
