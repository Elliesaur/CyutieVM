using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select;

/// <summary>Detects comparisons whose result no longer depends on their operands.</summary>
internal static class ComparisonVariance
{
    private const int Wide = 32;

    private const int Narrow = 4;

    private const int Edged = 4;

    private static readonly ulong[] Edges =
    [
        0, 1, unchecked((ulong)-1L), 2, unchecked((ulong)long.MinValue), 3, uint.MaxValue, 1UL << 32
    ];

    private static readonly IReadOnlySet<EClassId> Nothing = new HashSet<EClassId>();

    /// <summary>Returns the comparisons of a graph whose operand difference is constant.</summary>
    public static IReadOnlySet<EClassId> FindConstantComparisons(EGraph.EGraph graph)
    {
        Dictionary<EClassId, ENode> built = [];
        List<EClassId> comparisons = [];
        foreach (var (id, nodes) in graph.Classes())
        {
            var at = nodes.FindIndex(IsComparison);
            built[id] = nodes[at < 0 ? 0 : at];
            if (at >= 0) comparisons.Add(id);
        }

        if (comparisons.Count == 0) return Nothing;

        var narrow = Constant(graph, built, comparisons, Narrow);
        if (narrow.Count == 0) return Nothing;

        return new HashSet<EClassId>(ComparisonsOf(Constant(graph, built, ComparisonsOf(narrow), Wide)));
    }

    /// <summary>Throws when an extracted comparison has a constant operand difference.</summary>
    public static void Refuse(
        EGraph.EGraph graph,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyList<EClassId> roots,
        string where,
        EClassId? decided = null,
        IReadOnlySet<EClassId>? stated = null)
    {
        var comparisons = Comparisons(graph, choices, roots, decided);
        if (stated is { Count: > 0 })
        {
            var input = new HashSet<EClassId>(stated.Select(graph.Find));
            comparisons.RemoveAll(input.Contains);
        }

        if (comparisons.Count == 0) return;

        var narrow = Constant(graph, choices, comparisons, Narrow);
        if (narrow.Count == 0) return;

        var wide = Constant(graph, choices, ComparisonsOf(narrow), Wide);
        if (wide.Count == 0) return;

        var (comparison, difference) = wide[0];
        var node = choices[comparison];

        throw new CollapsedComparisonException(
            $"{where}: the {ComparisonName(node.Aux)} comparison at {comparison} has the constant difference "
            + $"{difference:X16} for all {Wide} operand vectors and the jump that reads its flags is decided at "
            + $"compile time. It compares {Describe(graph, choices, graph.Find(node.Children[0]), 3)} with "
            + $"{Describe(graph, choices, graph.Find(node.Children[1]), 3)} but the method's IL decides that from its "
            + "operands. The build would produce a wrong result.");
    }

    private static List<(EClassId Comparison, ulong Difference)> Constant(
        EGraph.EGraph graph,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyList<EClassId> comparisons,
        int width)
    {
        List<(EClassId Comparison, ulong Difference)> constant = [];
        Dictionary<EClassId, ulong[]> words = [];
        Dictionary<EClassId, bool> reaches = [];
        foreach (var comparison in comparisons)
        {
            var node = choices[comparison];
            var left = graph.Find(node.Children[0]);
            var right = graph.Find(node.Children[1]);
            Read(graph, choices, left, words, reaches, width);
            Read(graph, choices, right, words, reaches, width);

            // Comparisons of two constants do not depend on the program's inputs.
            if (!Open(graph, left, reaches) && !Open(graph, right, reaches)) continue;

            var difference = unchecked(words[left][0] - words[right][0]);
            var varies = false;
            for (var vector = 1; vector < width && !varies; vector++)
                varies = unchecked(words[left][vector] - words[right][vector]) != difference;

            if (!varies) constant.Add((comparison, difference));
        }

        return constant;
    }

    private static bool IsComparison(ENode node)
    {
        return node.Op == ENodeOp.Cmp && node.Children.Length >= 2;
    }

    private static List<EClassId> ComparisonsOf(List<(EClassId Comparison, ulong Difference)> read)
    {
        return [.. read.Select(one => one.Comparison)];
    }

    private static List<EClassId> Comparisons(
        EGraph.EGraph graph,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyList<EClassId> roots,
        EClassId? decided)
    {
        List<EClassId> found = [];
        HashSet<EClassId> seen = [];
        Stack<EClassId> pending = new();
        foreach (var root in roots) pending.Push(graph.Find(root));
        if (decided is { } settled) seen.Add(graph.Find(settled));

        while (pending.Count > 0)
        {
            var at = pending.Pop();
            if (!seen.Add(at)) continue;
            if (!choices.TryGetValue(at, out var node)) continue;
            if (IsComparison(node)) found.Add(at);

            foreach (var child in node.Children) pending.Push(graph.Find(child));
        }

        return found;
    }

    private static void Read(
        EGraph.EGraph graph,
        IReadOnlyDictionary<EClassId, ENode> choices,
        EClassId of,
        Dictionary<EClassId, ulong[]> words,
        Dictionary<EClassId, bool> reaches,
        int width)
    {
        HashSet<EClassId> walking = [];
        Stack<(EClassId At, bool Walked)> pending = new();
        pending.Push((graph.Find(of), false));

        while (pending.Count > 0)
        {
            var (at, walked) = pending.Pop();
            if (walked)
            {
                walking.Remove(at);
                Evaluate(graph, choices[at], at, words, reaches, width);
                continue;
            }

            if (words.ContainsKey(at)) continue;

            // Treats a class reached from itself as an input value to keep the walk finite.
            if (!choices.TryGetValue(at, out var node) || Arity(node) is not { } arity || !walking.Add(at))
            {
                words[at] = Chosen(at, width);
                reaches[at] = true;
                continue;
            }

            pending.Push((at, true));
            for (var operand = 0; operand < arity; operand++)
                pending.Push((graph.Find(node.Children[operand]), false));
        }
    }

    private static void Evaluate(
        EGraph.EGraph graph,
        ENode node,
        EClassId at,
        Dictionary<EClassId, ulong[]> words,
        Dictionary<EClassId, bool> reaches,
        int width)
    {
        var arity = Arity(node) ?? 0;
        var carried = false;
        for (var operand = 0; operand < arity; operand++)
            carried |= reaches[graph.Find(node.Children[operand])];

        var result = new ulong[width];
        for (var vector = 0; vector < width; vector++)
            result[vector] = Applied(graph, node, at, words, vector);

        words[at] = result;
        reaches[at] = carried;
    }

    private static int? Arity(ENode node)
    {
        return node.Op switch
        {
            ENodeOp.Const when node.Children.Length == 0 && node.Constant.Tag != ValueTag.F64 => 0,
            ENodeOp.Not or ENodeOp.Truncate when node.Children.Length == 1 => 1,
            ENodeOp.FaultingValue or ENodeOp.NullCheck or ENodeOp.CastCheck or ENodeOp.BoundsCheck
                when node.Children.Length >= 1 => 1,
            ENodeOp.Add or ENodeOp.Sub or ENodeOp.Mul or ENodeOp.And or ENodeOp.Or or ENodeOp.Xor
                or ENodeOp.Shl or ENodeOp.Shr or ENodeOp.Div or ENodeOp.Rem or ENodeOp.DivUn
                or ENodeOp.RemUn or ENodeOp.AddOvf or ENodeOp.SubOvf or ENodeOp.MulOvf
                when node.Children.Length == 2 => 2,
            ENodeOp.Cmp when node.Children.Length >= 2 => 2,
            ENodeOp.Select when node.Children.Length == 3 => 3,
            ENodeOp.SelectOnCompare when node.Children.Length == 4 => 3,
            _ => null
        };
    }

    private static ulong Applied(
        EGraph.EGraph graph, ENode node, EClassId at, Dictionary<EClassId, ulong[]> words, int vector)
    {
        if (node.Op == ENodeOp.Const) return unchecked((ulong)node.Constant.RawBits());

        // A guard node has more children than its arity reads.
        var arity = Arity(node) ?? 0;
        var a = words[graph.Find(node.Children[0])][vector];
        var b = arity > 1 ? words[graph.Find(node.Children[1])][vector] : 0UL;

        switch (node.Op)
        {
            case ENodeOp.Add or ENodeOp.AddOvf: return unchecked(a + b);
            case ENodeOp.Sub or ENodeOp.SubOvf: return unchecked(a - b);
            case ENodeOp.Mul or ENodeOp.MulOvf: return unchecked(a * b);
            case ENodeOp.And: return a & b;
            case ENodeOp.Or: return a | b;
            case ENodeOp.Xor: return a ^ b;
            case ENodeOp.Not: return ~a;
            case ENodeOp.Shl: return a << unchecked((int)b);
            case ENodeOp.Shr: return a >> unchecked((int)b);
            case ENodeOp.Div or ENodeOp.Rem: return Signed(node.Op, a, b);
            case ENodeOp.DivUn: return b == 0 ? 0UL : a / b;
            case ENodeOp.RemUn: return b == 0 ? 0UL : a % b;
            case ENodeOp.Truncate: return Narrowed(a, node.Aux);
            case ENodeOp.Cmp: return Compare(node.Aux, a, b) ? 1UL : 0UL;
            case ENodeOp.SelectOnCompare or ENodeOp.Select:
                return (SeededRandom.Hash(unchecked((ulong)at.Value), (ulong)vector) & 1) == 0
                    ? b
                    : words[graph.Find(node.Children[2])][vector];
            default: return a;
        }
    }

    private static ulong Signed(ENodeOp op, ulong a, ulong b)
    {
        long x = unchecked((long)a), y = unchecked((long)b);
        if (y == 0 || (x == long.MinValue && y == -1)) return 0UL;

        return unchecked((ulong)(op == ENodeOp.Div ? x / y : x % y));
    }

    private static ulong Narrowed(ulong a, int aux)
    {
        var (width, signed) = TruncateAux.Unpack(aux);
        if (width is not (8 or 16 or 32)) return a;

        var kept = (1UL << width) - 1;
        var narrowed = a & kept;

        return signed && (narrowed & (1UL << (width - 1))) != 0 ? narrowed | ~kept : narrowed;
    }

    private static bool Compare(int selector, ulong a, ulong b)
    {
        long x = unchecked((long)a), y = unchecked((long)b);

        return selector switch
        {
            CmpKind.Less => x < y,
            CmpKind.Greater => x > y,
            _ => x == y
        };
    }

    private static bool Open(
        EGraph.EGraph graph, EClassId of, IReadOnlyDictionary<EClassId, bool> reaches)
    {
        if (!reaches.TryGetValue(of, out var carried) || !carried) return false;
        if (!graph.Classes().TryGetValue(of, out var nodes)) return true;

        foreach (var node in nodes)
            if (node.Op == ENodeOp.Const && node.Children.Length == 0)
                return false;

        return true;
    }

    private static ulong[] Chosen(EClassId of, int width)
    {
        var chosen = new ulong[width];
        for (var vector = 0; vector < width; vector++)
        {
            var word = SeededRandom.Hash(unchecked((ulong)of.Value), (ulong)vector);
            chosen[vector] = vector < 2 * Edged && vector % 2 == 0
                ? Edges[(int)(word % (ulong)Edges.Length)]
                : word;
        }

        return chosen;
    }

    private static string Describe(
        EGraph.EGraph graph, IReadOnlyDictionary<EClassId, ENode> choices, EClassId of, int depth)
    {
        var at = graph.Find(of);
        if (!choices.TryGetValue(at, out var node)) return $"{at}?";
        if (node.Op == ENodeOp.Const) return $"{node.Constant.RawBits():X}";
        if (depth == 0) return $"{at}:{node.Op}";

        var arity = Arity(node) ?? 0;
        if (arity == 0) return $"{at}:{node.Op}/{node.Aux}";

        List<string> parts = [];
        for (var operand = 0; operand < arity; operand++)
            parts.Add(Describe(graph, choices, node.Children[operand], depth - 1));

        return $"{node.Op}/{node.Aux}({string.Join(", ", parts)})";
    }

    private static string ComparisonName(int selector)
    {
        return selector switch
        {
            CmpKind.Less => "less than",
            CmpKind.Greater => "greater than",
            _ => "equality"
        };
    }
}
