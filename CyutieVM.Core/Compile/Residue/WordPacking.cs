using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Compile.Residue;

internal static class WordPacking
{
    private const int Word = 64;

    public static ComparisonPack? Pack(EGraph.EGraph graph, IReadOnlyList<ComparedPair> pairs)
    {
        EClassId? state = null;
        var constant = 0UL;
        var offset = 0;
        var packed = 0;
        foreach (var pair in pairs)
        {
            if (pair.Width is <= 0 or > Word)
                throw new NotSupportedException(
                    $"This representation cannot hold a compared value of {pair.Width} bits.");

            if (offset + pair.Width > Word) break;

            var mask = pair.Width == Word ? ulong.MaxValue : (1UL << pair.Width) - 1;
            var field = graph.Add(new ENode(ENodeOp.And,
                [pair.Value, graph.AddConst(Value.I64(unchecked((long)mask)))]));
            if (offset > 0)
                field = graph.Add(new ENode(ENodeOp.Shl,
                    [field, graph.AddConst(Value.I64(offset))]));

            // An add works as an or here because the fields are disjoint. This machine has no or.
            state = state is { } held
                ? graph.Add(new ENode(ENodeOp.Add, [held, field]))
                : field;
            constant |= (unchecked((ulong)pair.Constant) & mask) << offset;
            offset += pair.Width;
            packed++;
        }

        // One packed pair is only the old comparison with a mask in front of it.
        return packed < 2 || state is not { } word
            ? null
            : new ComparisonPack(word, Value.I64(unchecked((long)constant)), packed);
    }
}
