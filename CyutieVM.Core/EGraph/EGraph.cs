using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph;

internal sealed class EGraph
{
    private readonly UnionFind _classes = new();
    private readonly Dictionary<ENode, EClassId> _hashcons = [];

    private readonly Dictionary<int, List<(ENode Node, EClassId Result)>> _parents = [];

    private readonly List<EClassId> _worklist = [];

    private readonly HashSet<EClassId> _computedClasses = [];

    private readonly HashSet<EClassId> _expandedClasses = [];

    private Dictionary<EClassId, List<ENode>>? _classNodes;

    public EClassId Add(ENode node)
    {
        var canonical = Canonicalize(node);
        if (_hashcons.TryGetValue(canonical, out var existing)) return Find(existing);

        var id = new EClassId(_classes.MakeSet());
        _hashcons[canonical] = id;
        _classNodes = null;
        _parents[id.Value] = [];
        foreach (var child in canonical.Children)
            _parents[Find(child).Value].Add((canonical, id));
        return id;
    }

    public EClassId AddConst(Value v)
    {
        return Add(new ENode(ENodeOp.Const, [], v));
    }

    public EClassId Find(EClassId id)
    {
        return new EClassId(_classes.Find(id.Value));
    }

    /// <summary>
    ///     Gets the nodes of each canonical class. The result is cached until the next insert, union or repair.
    /// </summary>
    public IReadOnlyDictionary<EClassId, List<ENode>> Classes()
    {
        if (_classNodes is not null) return _classNodes;

        var result = new Dictionary<EClassId, List<ENode>>();
        foreach (var (node, id) in _hashcons)
        {
            var canonical = Find(id);
            if (!result.TryGetValue(canonical, out var nodes))
                result[canonical] = nodes = [];
            nodes.Add(node);
        }

        return _classNodes = result;
    }

    /// <summary>Merges two classes and marks the graph dirty for rebuild.</summary>
    public EClassId Union(EClassId a, EClassId b)
    {
        var ra = Find(a);
        var rb = Find(b);
        if (ra == rb) return ra;

        _classNodes = null;
        var survivor = _classes.Union(ra.Value, rb.Value);
        var merged = new EClassId(survivor);
        var loser = survivor == ra.Value ? rb : ra;

        if (_parents.Remove(loser.Value, out List<(ENode, EClassId)>? loserParents))
        {
            if (!_parents.TryGetValue(merged.Value, out List<(ENode, EClassId)>? mergedParents))
                _parents[merged.Value] = mergedParents = [];
            mergedParents.AddRange(loserParents);
        }

        _worklist.Add(merged);
        return merged;
    }

    /// <summary>Requires that a class be emitted as a computation even if it equals a constant.</summary>
    public void RequireComputed(EClassId id)
    {
        _computedClasses.Add(Find(id));
    }

    public bool IsComputed(EClassId id)
    {
        return _computedClasses.Contains(Find(id));
    }

    /// <summary>Records that an expansion widened a class with a second shape of its value.</summary>
    public void MarkExpanded(EClassId id)
    {
        _expandedClasses.Add(Find(id));
    }

    public bool IsExpanded(EClassId id)
    {
        return _expandedClasses.Contains(Find(id));
    }

    /// <summary>Restores congruence after unions.</summary>
    public void Rebuild()
    {
        while (_worklist.Count > 0)
        {
            List<EClassId> todo = [.. _worklist];
            _worklist.Clear();

            var seen = new HashSet<EClassId>();
            foreach (var id in todo)
                if (seen.Add(Find(id)))
                    Repair(Find(id));
        }

        Recanonicalize(_computedClasses);
        Recanonicalize(_expandedClasses);
    }

    private void Recanonicalize(HashSet<EClassId> recorded)
    {
        if (recorded.Count == 0) return;

        List<EClassId> canonical = [.. recorded.Select(Find)];
        recorded.Clear();
        recorded.UnionWith(canonical);
    }

    private void Repair(EClassId eclass)
    {
        var root = Find(eclass);
        if (!_parents.TryGetValue(root.Value, out var parents) || parents.Count == 0)
            return;

        _classNodes = null;

        // Snapshot the parent list. The Union calls below may append to it and break enumeration.
        var snapshotCount = parents.Count;
        var snapshot = new (ENode Node, EClassId Result)[snapshotCount];
        parents.CopyTo(snapshot);

        foreach (var (node, _) in snapshot)
            _hashcons.Remove(node);

        var newParents = new Dictionary<ENode, EClassId>();
        foreach (var (node, result) in snapshot)
        {
            var canonicalNode = Canonicalize(node);
            var canonicalResult = Find(result);
            if (newParents.TryGetValue(canonicalNode, out var existing))
            {
                if (existing != canonicalResult) Union(existing, canonicalResult);
            }
            else
            {
                newParents[canonicalNode] = canonicalResult;
            }
        }

        var updated = new List<(ENode, EClassId)>(newParents.Count);
        foreach (var (canonicalNode, canonicalResult) in newParents)
        {
            var finalResult = Find(canonicalResult);
            _hashcons[canonicalNode] = finalResult;
            updated.Add((canonicalNode, finalResult));

            // A node is a parent of every child and is filed under each one. A later union would otherwise leave a
            // stale hash-cons entry. The root's list is skipped because it is rebuilt below.
            foreach (var rawChild in canonicalNode.Children)
            {
                var child = Find(rawChild);
                if (child.Value == root.Value) continue;
                if (!_parents.TryGetValue(child.Value, out List<(ENode, EClassId)>? childParents))
                    _parents[child.Value] = childParents = [];
                if (!childParents.Contains((canonicalNode, finalResult)))
                    childParents.Add((canonicalNode, finalResult));
            }
        }

        var now = Find(eclass);
        if (now.Value == root.Value)
        {
            // This class is still the survivor. Keep the entries a re-entrant Union appended past the snapshot. The
            // next repair canonicalizes them.
            var live = _parents[root.Value];
            for (var i = snapshotCount; i < live.Count; i++)
                updated.Add(live[i]);
            _parents[root.Value] = updated;
        }
        // This class merged into another during the loop. Writing here would overwrite the list of the survivor.
    }

    private ENode Canonicalize(ENode node)
    {
        if (node.Children.Length == 0) return node;
        var children = new EClassId[node.Children.Length];
        for (var i = 0; i < children.Length; i++) children[i] = Find(node.Children[i]);
        return new ENode(node.Op, children, node.Constant, node.Aux);
    }
}
