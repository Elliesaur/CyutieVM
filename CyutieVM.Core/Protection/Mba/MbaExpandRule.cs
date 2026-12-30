using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph.Rules;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>Adds a second equivalent mixed boolean-arithmetic form beside each arithmetic node it matches.</summary>
internal sealed class MbaExpandRule : AlgebraicRule
{
    private const int WholeWidth = 64;

    private readonly int _budget;
    private readonly LinearMbaEngine _engine;
    private readonly KeySchedule _keys;
    private readonly int _methodProgramIndex;
    private readonly int _startOrdinal;

    public MbaExpandRule(LinearMbaEngine engine, KeySchedule keys, int methodProgramIndex, int budget,
        int startOrdinal = 0)
    {
        _engine = engine;
        _keys = keys;
        _methodProgramIndex = methodProgramIndex;
        _budget = budget;
        _startOrdinal = startOrdinal;
    }

    public int ConsumedOrdinals { get; private set; }

    /// <summary>Gets how many of the last search's matches covered a whole subtree.</summary>
    public int WholeForms { get; private set; }

    public override string Name => "mba-expand";

    public override IEnumerable<RuleMatch> Search(EGraph.EGraph graph)
    {
        List<RuleMatch> matches = [];
        var ordinal = _startOrdinal;
        ConsumedOrdinals = 0;
        WholeForms = 0;

        foreach (var cid in graph.Classes().Keys.OrderBy(c => c.Value))
        {
            if (matches.Count >= _budget) break;

            // An earlier match may have grown the graph. Read the class again.
            if (!graph.Classes().TryGetValue(cid, out var nodes)) continue;

            // Try the whole subtree first to fuse its operations into one combination. A single operation is left to
            // the loop below.
            if (LinearForm.Of(graph, cid, WholeWidth) is { Nodes: >= 4 } form)
            {
                var formKey = _keys.SelectionVarietyKey(new SiteId(_methodProgramIndex, ordinal));
                if (_engine.Rewrite(graph, form, formKey) is { } fused)
                {
                    ordinal++;
                    ConsumedOrdinals++;
                    WholeForms++;
                    matches.Add(Rewrite(cid, fused));
                    continue;
                }
            }

            foreach (var node in nodes.OrderBy(n => (int)n.Op).ThenBy(n => n.Aux).ToList())
            {
                if (matches.Count >= _budget) break;
                if (node.Children.Length != 2) continue;

                var key = _keys.SelectionVarietyKey(new SiteId(_methodProgramIndex, ordinal));
                if (_engine.Rewrite(graph, node, key) is not { } expanded) continue;

                ordinal++;
                ConsumedOrdinals++;
                matches.Add(Rewrite(cid, expanded));
                break; // One expansion per class is enough.
            }
        }

        return matches;
    }
}
