using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extensions;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select;

/// <summary>Writes an expression of the compiler's own representation for a target that has a stack.</summary>
internal abstract class StackWriter<TValue>
    where TValue : class
{
    private readonly IReadOnlyDictionary<EClassId, ENode>? _chosen;
    private readonly EGraph.EGraph _graph;
    private readonly Dictionary<EClassId, TValue> _values = [];
    private readonly Dictionary<EClassId, int> _reads = [];
    private IReadOnlyDictionary<EClassId, List<ENode>> _classes = new Dictionary<EClassId, List<ENode>>();

    protected StackWriter(EGraph.EGraph graph, IReadOnlyDictionary<EClassId, ENode>? chosen = null)
    {
        _graph = graph;
        _chosen = chosen;
    }

    protected void Walk(EClassId root, IReadOnlyDictionary<EClassId, TValue> arrived)
    {
        _values.Clear();
        _reads.Clear();
        _classes = _graph.Classes();

        foreach (var (id, held) in arrived) _values[_graph.Find(id)] = held;

        Count(root);
        Emit(root);
    }

    /// <summary>Finishes one operand on the stack before the next one is written.</summary>
    protected virtual void AfterOperand(ENode parent, int index, EClassId child)
    {
    }

    protected abstract void Constant(Value value);

    /// <summary>Writes the caller's value at a position.</summary>
    protected abstract void Read(int index);

    /// <summary>Writes a node's operation after its children.</summary>
    protected abstract void Operation(ENode node);

    /// <summary>Keeps the value on top of the stack for a later read and leaves it on the stack.</summary>
    protected abstract TValue Save(ENode node);

    protected abstract void Reuse(TValue held);

    private void Count(EClassId id)
    {
        id = _graph.Find(id);

        // Nothing under a class that already has a location is counted.
        if (_values.ContainsKey(id)) return;

        if (_reads.TryGetValue(id, out var seen))
        {
            _reads[id] = seen + 1;
            return;
        }

        _reads[id] = 1;
        var counted = NodeOf(id);
        foreach (var child in Operands(counted)) Count(child);
    }

    private void Emit(EClassId id)
    {
        id = _graph.Find(id);
        if (_values.TryGetValue(id, out var already))
        {
            Reuse(already);
            return;
        }

        var node = NodeOf(id);
        var position = 0;
        foreach (var child in Operands(node))
        {
            Emit(child);
            AfterOperand(node, position++, child);
        }

        switch (node.Op)
        {
            case ENodeOp.Const:
                Constant(node.Constant);
                break;

            case ENodeOp.Param:
                Read(node.Aux);
                break;

            default:
                Operation(node);
                break;
        }

        if (_reads[id] > 1) _values[id] = Save(node);
    }

    protected virtual IEnumerable<EClassId> Operands(ENode node)
    {
        var operands = node.Op.OrderedByLastChild() ? node.Children.Length - 1 : node.Children.Length;
        for (var index = 0; index < operands; index++) yield return node.Children[index];
    }

    protected bool TryLocation(EClassId id, out TValue held)
    {
        return _values.TryGetValue(_graph.Find(id), out held!);
    }

    protected ENode NodeOf(EClassId id)
    {
        if (_chosen is not null)
            return _chosen.TryGetValue(id, out var picked)
                ? picked
                : throw new NotSupportedException(
                    $"The extraction chose no form for class {id} and there is nothing to write for it. Extract every "
                    + "class the expression reaches.");

        if (_classes.TryGetValue(id, out var nodes) && nodes.Count == 1) return nodes[0];

        throw new NotSupportedException(
            $"The class {id} holds {(_classes.TryGetValue(id, out var held) ? held.Count : 0)} nodes and a writer "
            + "picks none of them. Extract a form first and then write that.");
    }
}
