namespace CyutieVM.Core.Compile.Calls;

/// <summary>Merges program indices into convention classes. Each class is identified by its lowest index.</summary>
internal sealed class ConventionMerge
{
    private readonly Dictionary<int, int> _parent = [];

    internal void Merge(IReadOnlyList<int> members)
    {
        for (var i = 0; i < members.Count; i++)
        {
            Introduce(members[i]);
            if (i > 0) Union(members[0], members[i]);
        }
    }

    internal int NameOf(int member)
    {
        Introduce(member);
        return Find(member);
    }

    internal IReadOnlyDictionary<int, int> NameEveryMember()
    {
        var named = new Dictionary<int, int>(_parent.Count);
        foreach (var member in _parent.Keys) named[member] = Find(member);
        return named;
    }

    private void Introduce(int member)
    {
        _parent.TryAdd(member, member);
    }

    private int Find(int member)
    {
        var root = member;
        while (_parent[root] != root) root = _parent[root];

        while (_parent[member] != root)
        {
            var next = _parent[member];
            _parent[member] = root;
            member = next;
        }

        return root;
    }

    private void Union(int left, int right)
    {
        var leftRoot = Find(left);
        var rightRoot = Find(right);
        if (leftRoot == rightRoot) return;

        if (leftRoot < rightRoot) _parent[rightRoot] = leftRoot;
        else _parent[leftRoot] = rightRoot;
    }
}
