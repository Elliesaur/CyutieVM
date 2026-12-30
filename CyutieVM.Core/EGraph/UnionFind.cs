namespace CyutieVM.Core.EGraph;

internal sealed class UnionFind
{
    private readonly List<int> _parent = [];
    private readonly List<int> _rank = [];

    public int MakeSet()
    {
        _parent.Add(_parent.Count);
        _rank.Add(0);
        return _parent.Count - 1;
    }

    public int Find(int x)
    {
        var root = x;
        while (_parent[root] != root) root = _parent[root];
        while (_parent[x] != root)
        {
            var next = _parent[x];
            _parent[x] = root;
            x = next;
        }

        return root;
    }

    public int Union(int a, int b)
    {
        var ra = Find(a);
        var rb = Find(b);
        if (ra == rb) return ra;
        if (_rank[ra] < _rank[rb]) (ra, rb) = (rb, ra);
        _parent[rb] = ra;
        if (_rank[ra] == _rank[rb]) _rank[ra]++;
        return ra;
    }
}
