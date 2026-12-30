using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Protection.Mba;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Moves a literal's decode into its class to keep plain literals out of bodies.</summary>
internal sealed class ConstantEncodingPass : IGraphExpansion
{
    private readonly int _budget;
    private readonly IReadOnlyList<IEncoding> _encodings;
    private readonly KeySchedule _keys;
    private int _ordinal;
    private int _spent;

    public ConstantEncodingPass(KeySchedule keys, int budget)
    {
        _keys = keys;
        _budget = budget;
        _encodings = [new ComplementAddEncoding()];
    }

    public int Run(EGraph.EGraph graph, int methodProgramIndex)
    {
        var remaining = _budget - _spent;
        if (remaining <= 0) return 0;

        var encoded = 0;

            // Widest first. Class order would spend the budget on small constants. A site's ordinal follows this order.
        List<(EClassId Class, ENode Node)> candidates = [];
        foreach (var (cid, nodes) in graph.Classes())
        {
            foreach (var node in nodes)
            {
                if (node.Op != ENodeOp.Const || node.Children.Length != 0) continue;
                if (node.Constant.Tag != ValueTag.I64) continue;

                candidates.Add((cid, node));

                break;
            }
        }

        foreach (var (cid, node) in candidates
                     .OrderByDescending(one => Magnitude(one.Node))
                     .ThenBy(one => one.Class.Value)
                     .ToList())
        {
            if (encoded >= remaining) break;
            if (!graph.Classes().ContainsKey(cid)) continue;

            var key = _keys.EncodingKey(new SiteId(methodProgramIndex, _ordinal++));
            var encoding = _encodings[key[0] % _encodings.Count];

            var carrier = graph.Add(new ENode(ENodeOp.Const, [], encoding.Encode(node.Constant, key)));
            if (carrier == cid) continue;

            graph.Union(cid, encoding.Decode(key).Build(graph, carrier, carrier));

            // A union alone would let a sampler keep the literal.
            graph.RequireComputed(cid);
            encoded++;
        }

        if (encoded > 0) graph.Rebuild();
        _spent += encoded;

        return encoded;
    }

    private static ulong Magnitude(ENode node)
    {
        var value = node.Constant.AsI64();

        return value < 0 ? (ulong)-(value + 1) + 1 : (ulong)value;
    }
}
