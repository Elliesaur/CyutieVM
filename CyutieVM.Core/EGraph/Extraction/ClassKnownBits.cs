using System.Numerics;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Extraction;

internal sealed class ClassKnownBits
{
    private const int Width = 64;

    private const ulong Sign = 1UL << (Width - 1);

    private const int Rounds = 256;

    private readonly IReadOnlyDictionary<EClassId, (ulong Zero, ulong One)> _bits;
    private readonly EGraph _graph;

    private ClassKnownBits(EGraph graph, IReadOnlyDictionary<EClassId, (ulong Zero, ulong One)> bits)
    {
        _graph = graph;
        _bits = bits;
    }

    public static ClassKnownBits Compute(EGraph graph)
    {
        return Compute(graph, null);
    }

    public static ClassKnownBits Compute(
        EGraph graph, IReadOnlyDictionary<EClassId, (ulong Zero, ulong One)>? seeds)
    {
        var classes = graph.Classes();
        Dictionary<EClassId, (ulong Zero, ulong One)> bits = [];

        if (seeds is not null)
            foreach (var (cid, known) in seeds)
                if (classes.ContainsKey(graph.Find(cid)))
                    bits[graph.Find(cid)] = known;

        for (var round = 0; round < Rounds; round++)
        {
            var changed = false;
            foreach (var (cid, nodes) in classes)
            {
                bits.TryGetValue(cid, out var known);
                foreach (var node in nodes)
                {
                    var (zero, one) = Transfer(node, graph, classes, bits);
                    known = (known.Zero | zero, known.One | one);
                }

                if (bits.TryGetValue(cid, out var current) && current == known) continue;
                bits[cid] = known;
                changed = true;
            }

            if (!changed) break;
        }

        return new ClassKnownBits(graph, bits);
    }

    public ulong ZeroOf(EClassId id)
    {
        return Of(id).Zero;
    }

    public ulong OneOf(EClassId id)
    {
        return Of(id).One;
    }

    public (ulong Zero, ulong One) Of(EClassId id)
    {
        return _bits.TryGetValue(_graph.Find(id), out var known) ? known : (0UL, 0UL);
    }

    private static (ulong Zero, ulong One) Transfer(
        ENode node,
        EGraph graph,
        IReadOnlyDictionary<EClassId, List<ENode>> classes,
        IReadOnlyDictionary<EClassId, (ulong Zero, ulong One)> bits)
    {
        switch (node.Op)
        {
            case ENodeOp.Const when node.Constant.Tag == ValueTag.I64:
            {
                var word = unchecked((ulong)node.Constant.AsI64());
                return (~word, word);
            }

            case ENodeOp.Not when node.Children.Length == 1:
            {
                var a = Read(node.Children[0], graph, bits);
                return (a.One, a.Zero);
            }

            case ENodeOp.And when node.Children.Length == 2:
            {
                var (a, b) = Pair(node, graph, bits);
                return (a.Zero | b.Zero, a.One & b.One);
            }

            case ENodeOp.Or when node.Children.Length == 2:
            {
                var (a, b) = Pair(node, graph, bits);
                return (a.Zero & b.Zero, a.One | b.One);
            }

            case ENodeOp.Xor when node.Children.Length == 2:
            {
                var (a, b) = Pair(node, graph, bits);
                var decided = (a.Zero | a.One) & (b.Zero | b.One);
                var differing = a.One ^ b.One;
                return (decided & ~differing, decided & differing);
            }

            case ENodeOp.Shl when Shift(node, graph, classes) is { } left:
            {
                var a = Read(node.Children[0], graph, bits);
                return ((a.Zero << left) | Low(left), a.One << left);
            }

            case ENodeOp.Shr when Shift(node, graph, classes) is { } right:
            {
                var a = Read(node.Children[0], graph, bits);
                return ((a.Zero >> right) | ~Low(Width - right), a.One >> right);
            }

            case ENodeOp.Mul when node.Children.Length == 2:
            {
                var (a, b) = Pair(node, graph, bits);
                return (Low(LowZeros(a.Zero) + LowZeros(b.Zero)), 0);
            }

            case ENodeOp.Add or ENodeOp.Sub when node.Children.Length == 2:
            {
                var (a, b) = Pair(node, graph, bits);
                return (Low(LowZeros(a.Zero & b.Zero)), 0);
            }

            case ENodeOp.Select when node.Children.Length == 3:
            {
                var taken = Read(node.Children[1], graph, bits);
                var untaken = Read(node.Children[2], graph, bits);
                return (taken.Zero & untaken.Zero, taken.One & untaken.One);
            }

            case ENodeOp.Truncate when node.Children.Length == 1:
                return NarrowBits(Read(node.Children[0], graph, bits), node.Aux);

            case ENodeOp.FaultingValue or ENodeOp.NullCheck or ENodeOp.CastCheck
                when node.Children.Length >= 1:
                return Read(node.Children[0], graph, bits);

            // A bounds check faults on a negative index.
            case ENodeOp.BoundsCheck when node.Children.Length >= 1:
            {
                var a = Read(node.Children[0], graph, bits);
                return (a.Zero | Sign, a.One & ~Sign);
            }

            default:
                return (0, 0);
        }
    }

    private static (ulong Zero, ulong One) NarrowBits((ulong Zero, ulong One) a, int aux)
    {
        var (width, signed) = TruncateAux.Unpack(aux);
        if (width is not (8 or 16 or 32)) return (0, 0);

        var kept = Low(width);
        var zero = a.Zero & kept;
        var one = a.One & kept;
        var sign = 1UL << (width - 1);

        if (!signed) return (zero | ~kept, one);
        if ((a.Zero & sign) != 0) return (zero | ~kept, one);

        return (a.One & sign) != 0 ? (zero, one | ~kept) : (zero, one);
    }

    private static ((ulong Zero, ulong One) A, (ulong Zero, ulong One) B) Pair(
        ENode node, EGraph graph, IReadOnlyDictionary<EClassId, (ulong Zero, ulong One)> bits)
    {
        return (Read(node.Children[0], graph, bits), Read(node.Children[1], graph, bits));
    }

    private static (ulong Zero, ulong One) Read(
        EClassId id, EGraph graph, IReadOnlyDictionary<EClassId, (ulong Zero, ulong One)> bits)
    {
        return bits.TryGetValue(graph.Find(id), out var known) ? known : (0UL, 0UL);
    }

    private static int? Shift(
        ENode node, EGraph graph, IReadOnlyDictionary<EClassId, List<ENode>> classes)
    {
        if (node.Children.Length != 2) return null;
        if (!classes.TryGetValue(graph.Find(node.Children[1]), out var nodes)) return null;

        foreach (var member in nodes)
        {
            if (member.Op != ENodeOp.Const || member.Constant.Tag != ValueTag.I64) continue;

            var distance = member.Constant.AsI64();
            if (distance >= 0 && distance < Width) return (int)distance;
        }

        return null;
    }

    private static ulong Low(int count)
    {
        if (count <= 0) return 0;
        return count >= Width ? ulong.MaxValue : (1UL << count) - 1;
    }

    private static int LowZeros(ulong zero)
    {
        return BitOperations.TrailingZeroCount(~zero);
    }
}
