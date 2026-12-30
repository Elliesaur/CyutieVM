using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Rules;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>Unions each narrowing with the same narrowing expressed as arithmetic.</summary>
internal sealed class NarrowIdentityRule : AlgebraicRule
{
    private readonly int _budget;

    public NarrowIdentityRule(int budget)
    {
        _budget = budget;
    }

    public override string Name => "narrow-identity";

    public override IEnumerable<RuleMatch> Search(EGraph.EGraph graph)
    {
        List<RuleMatch> matches = [];
        foreach (var cid in graph.Classes().Keys.OrderBy(c => c.Value))
        {
            if (matches.Count >= _budget) break;
            if (!graph.Classes().TryGetValue(cid, out var nodes)) continue;

            foreach (var node in nodes.OrderBy(n => n.Aux).ToList())
            {
                if (node.Op != ENodeOp.Truncate || node.Children.Length != 1) continue;
                if (NarrowIdentity.Build(graph, node.Children[0], node.Aux) is not { } stated) continue;

                matches.Add(Rewrite(cid, stated));
                break;
            }
        }

        return matches;
    }
}
