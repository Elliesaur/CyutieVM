using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>A whole subtree read as one target for the linear solver.</summary>
internal sealed class LinearForm
{
    public const int MaxLeaves = 2;

    private const int MostNodes = 64;

    private readonly List<Step> _steps;

    private LinearForm(IReadOnlyList<EClassId> leaves, List<Step> steps, ulong[] target, int width, int nodes)
    {
        Leaves = leaves;
        _steps = steps;
        Target = target;
        Width = width;
        Nodes = nodes;
    }

    /// <summary>Gets the leaf values. Their order is the bit order of the target's rows.</summary>
    public IReadOnlyList<EClassId> Leaves { get; }

    /// <summary>Gets the value the combination must take at each assignment of the leaves.</summary>
    public ulong[] Target { get; }

    /// <summary>Gets the width the target is congruent at.</summary>
    public int Width { get; }

    /// <summary>Gets the number of steps in the form.</summary>
    public int Nodes { get; }

    /// <summary>Reads a subtree as a form. Returns <c>null</c> if it is not one or the width is unsupported.</summary>
    public static LinearForm? Of(EGraph.EGraph graph, EClassId root, int width)
    {
        if (width is not (8 or 16 or 32 or 64)) return null;

        List<EClassId> leaves = [];
        List<Step> steps = [];
        var nodes = 0;

        if (!Walk(graph, graph.Find(root), leaves, steps, [], ref nodes, bitwise: false)) return null;

        // One step is a bare value and no leaf is a constant. Neither is worth a rewrite.
        if (leaves.Count == 0 || steps.Count < 2) return null;

        // The basis is written over two variables. A single value fills both slots.
        if (leaves.Count == 1) leaves.Add(leaves[0]);

        var mask = Mask(width);
        var rows = 1 << leaves.Count;
        var target = new ulong[rows];
        var bound = new ulong[leaves.Count];

        for (var row = 0; row < rows; row++)
        {
            // The first value is the row's high bit. The basis tables count their assignments the same way.
            for (var leaf = 0; leaf < leaves.Count; leaf++)
                bound[leaf] = (row & (1 << (leaves.Count - 1 - leaf))) != 0 ? mask : 0UL;

            // Each true basis function is the word of all ones here and that word is -1. The target is negated to
            // match.
            target[row] = unchecked(0UL - Evaluate(steps, bound, mask)) & mask;
        }

        return new LinearForm(leaves, steps, target, width, steps.Count);
    }

    public ulong Apply(IReadOnlyList<ulong> leaves)
    {
        return Evaluate(_steps, leaves, Mask(Width));
    }

    public static ulong Mask(int width)
    {
        return width >= 64 ? ~0UL : (1UL << width) - 1;
    }

    private static bool Walk(
        EGraph.EGraph graph, EClassId cid, List<EClassId> leaves, List<Step> steps,
        HashSet<EClassId> onPath, ref int nodes, bool bitwise)
    {
        if (++nodes > MostNodes) return false;

        // A class reached from inside itself is a cycle. Reading it again would never end.
        if (!onPath.Add(cid)) return false;

        try
        {
            // A failed descent must leave nothing behind.
            var heldSteps = steps.Count;
            var heldLeaves = leaves.Count;
            var heldNodes = nodes;

            if (ChooseNode(graph, cid, bitwise) is { } node
                && Descend(graph, node, leaves, steps, onPath, ref nodes))
                return true;

            steps.RemoveRange(heldSteps, steps.Count - heldSteps);
            leaves.RemoveRange(heldLeaves, leaves.Count - heldLeaves);
            nodes = heldNodes;

            return Leaf(cid, leaves, steps);
        }
        finally
        {
            onPath.Remove(cid);
        }
    }

    private static ENode? ChooseNode(EGraph.EGraph graph, EClassId cid, bool bitwise)
    {
        if (!graph.Classes().TryGetValue(cid, out var nodes)) return null;

        foreach (var node in nodes)
            if (IsAllowed(node, bitwise))
                return node;

        return null;
    }

    private static bool IsAllowed(ENode node, bool bitwise)
    {
        return node.Op switch
        {
            ENodeOp.And or ENodeOp.Or or ENodeOp.Xor => node.Children.Length == 2,

            // The complement of a linear value is minus it less one and stays linear.
            ENodeOp.Not => node.Children.Length == 1,

            // A bitwise operation over a sum or a scaled value is not linear. These are read only where nothing above
            // is bitwise.
            ENodeOp.Add or ENodeOp.Sub => !bitwise && node.Children.Length == 2,
            ENodeOp.Mul or ENodeOp.Shl => !bitwise && node.Children.Length == 2,
            _ => false
        };
    }

    private static bool Descend(
        EGraph.EGraph graph, ENode node, List<EClassId> leaves, List<Step> steps,
        HashSet<EClassId> onPath, ref int nodes)
    {
        if (node.Op is ENodeOp.Not)
        {
            if (!Walk(graph, graph.Find(node.Children[0]), leaves, steps, onPath, ref nodes, false))
                return false;

            steps.Add(new Step(StepKind.Not, 0));

            return true;
        }

        if (node.Op is ENodeOp.Mul or ENodeOp.Shl)
        {
            var scale = Scale(graph, node);
            if (scale is not { } by) return false;

            if (!Walk(graph, graph.Find(node.Children[0]), leaves, steps, onPath, ref nodes, false))
                return false;

            steps.Add(new Step(StepKind.Scale, by));

            return true;
        }

        var under = node.Op is ENodeOp.And or ENodeOp.Or or ENodeOp.Xor;
        if (!Walk(graph, graph.Find(node.Children[0]), leaves, steps, onPath, ref nodes, under)) return false;
        if (!Walk(graph, graph.Find(node.Children[1]), leaves, steps, onPath, ref nodes, under)) return false;

        steps.Add(new Step(Binary(node.Op), 0));

        return true;
    }

    private static ulong? Scale(EGraph.EGraph graph, ENode node)
    {
        if (Constant(graph, node.Children[1]) is not { } by) return null;

        return node.Op is ENodeOp.Shl ? by >= 64 ? null : 1UL << (int)by : by;
    }

    private static ulong? Constant(EGraph.EGraph graph, EClassId cid)
    {
        if (!graph.Classes().TryGetValue(graph.Find(cid), out var nodes)) return null;

        foreach (var node in nodes)
            if (node.Op == ENodeOp.Const && node.Children.Length == 0)
                return unchecked((ulong)node.Constant.RawBits());

        return null;
    }

    private static bool Leaf(EClassId cid, List<EClassId> leaves, List<Step> steps)
    {
        var at = leaves.IndexOf(cid);
        if (at < 0)
        {
            if (leaves.Count == MaxLeaves) return false;

            at = leaves.Count;
            leaves.Add(cid);
        }

        steps.Add(new Step(StepKind.Leaf, (ulong)at));

        return true;
    }

    private static StepKind Binary(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Add => StepKind.Add,
            ENodeOp.Sub => StepKind.Sub,
            ENodeOp.And => StepKind.And,
            ENodeOp.Or => StepKind.Or,
            _ => StepKind.Xor
        };
    }

    private static ulong Evaluate(List<Step> steps, IReadOnlyList<ulong> leaves, ulong mask)
    {
        Stack<ulong> held = new();
        foreach (var step in steps)
        {
            switch (step.Kind)
            {
                case StepKind.Leaf:
                    held.Push(leaves[(int)step.Word] & mask);
                    break;
                case StepKind.Not:
                    held.Push(~held.Pop() & mask);
                    break;
                case StepKind.Scale:
                    held.Push(unchecked(held.Pop() * step.Word) & mask);
                    break;
                default:
                    var right = held.Pop();
                    var left = held.Pop();
                    held.Push(Combine(step.Kind, left, right) & mask);
                    break;
            }
        }

        return held.Pop();
    }

    private static ulong Combine(StepKind kind, ulong left, ulong right)
    {
        return kind switch
        {
            StepKind.Add => unchecked(left + right),
            StepKind.Sub => unchecked(left - right),
            StepKind.And => left & right,
            StepKind.Or => left | right,
            _ => left ^ right
        };
    }

    private enum StepKind
    {
        Leaf,
        Not,
        Scale,
        Add,
        Sub,
        And,
        Or,
        Xor
    }

    private readonly record struct Step(StepKind Kind, ulong Word);
}
