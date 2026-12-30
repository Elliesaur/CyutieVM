using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Rules;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>
///     Adds <c>f(x) == f(C)</c> beside each equality against a constant. <c>f</c> is a build-seeded bijection and
///     <c>f(C)</c> is folded.
/// </summary>
internal sealed class HashedEqualityRule : AlgebraicRule
{
    private readonly IReadOnlySet<EClassId>? _aimedAt;

    private readonly int _budget;
    private readonly KeySchedule _keys;
    private readonly int _methodProgramIndex;
    private readonly int _startOrdinal;

    public HashedEqualityRule(
        KeySchedule keys, int methodProgramIndex, int budget, int startOrdinal = 0,
        IReadOnlySet<EClassId>? aimedAt = null)
    {
        _keys = keys;
        _methodProgramIndex = methodProgramIndex;
        _budget = budget;
        _startOrdinal = startOrdinal;
        _aimedAt = aimedAt;
    }

    public int ConsumedOrdinals { get; private set; }

    public override string Name => "hashed-equality";

    public override IEnumerable<RuleMatch> Search(EGraph.EGraph graph)
    {
        List<RuleMatch> matches = [];
        var ordinal = _startOrdinal;
        ConsumedOrdinals = 0;

        var classes = graph.Classes();
        var constants = ConstantClasses(graph);

        // The order is fixed to keep builds reproducible byte for byte.
        var order = classes.Keys
            .OrderBy(c => _aimedAt is not null && _aimedAt.Contains(c) ? 0 : 1)
            .ThenBy(c => c.Value);

        foreach (var cid in order)
        {
            if (matches.Count >= _budget) break;

            foreach (var node in classes[cid].OrderBy(n => (int)n.Op).ThenBy(n => n.Aux).ToList())
            {
                if (node.Op != ENodeOp.Cmp || node.Aux != CmpKind.Equal || node.Children.Length != 3) continue;
                if (LiteralOperandOf(graph, constants, node) is not { } site) continue;
                if (site.Value == cid) continue;

                var mixer = new EqualityMixer(_keys.EqualityMixerKey(new SiteId(_methodProgramIndex, ordinal)));
                var mixedValue = mixer.Build(graph, site.Value);
                var mixedLiteral = graph.AddConst(
                    Value.I64(unchecked((long)mixer.Apply(unchecked((ulong)site.Literal.RawBits())))));

                ordinal++;
                ConsumedOrdinals++;
                matches.Add(Rewrite(cid, graph.Add(new ENode(ENodeOp.Cmp,
                    [mixedValue, mixedLiteral, node.Children[2]], aux: CmpKind.Equal))));
                break; // One rewrite per class is enough.
            }
        }

        return matches;
    }

    private static (EClassId Value, Values.Value Literal)? LiteralOperandOf(
        EGraph.EGraph graph, IReadOnlyDictionary<EClassId, Value> constants, ENode node)
    {
        var left = graph.Find(node.Children[0]);
        var right = graph.Find(node.Children[1]);
        if (left == right) return null;

        var leftIsLiteral = constants.TryGetValue(left, out var leftValue);
        var rightIsLiteral = constants.TryGetValue(right, out var rightValue);
        if (leftIsLiteral == rightIsLiteral) return null;

        var (value, literal) = leftIsLiteral ? (right, leftValue) : (left, rightValue);
        return BuildTimeLiterals.HasValue(literal) ? (value, literal) : null;
    }
}
