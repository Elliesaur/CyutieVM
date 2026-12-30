using System.Buffers.Binary;
using CyutieVM.Core.Crypto.Watermark;

namespace CyutieVM.Core.EGraph.Extraction;

/// <summary>
///     Extracts a program from a saturated e-graph. <see cref="ExtractionPolicy.Cost" /> takes the cheapest form and
///     <see cref="ExtractionPolicy.Hardening" /> takes a random form per site within a cost budget.
/// </summary>
internal sealed class Extractor
{
    private readonly ICostModel _cost;
    private readonly HardeningContext? _hardening;
    private readonly ExtractionPolicy _policy;

    public Extractor(ICostModel cost, ExtractionPolicy policy, HardeningContext? hardening = null)
    {
        _cost = cost;
        _policy = policy;
        _hardening = hardening;
    }

    public Extraction Extract(EGraph graph, EClassId root)
    {
        var choice = ChooseCheapestNodes(graph);

        var canonicalRoot = graph.Find(root);
        if (!choice.ContainsKey(canonicalRoot))
            throw new InvalidOperationException($"No finite-cost extraction exists for root {canonicalRoot}.");
        return new Extraction { Choices = choice, Root = canonicalRoot };
    }

    /// <summary>Chooses one node for every class. All the roots share these choices.</summary>
    public IReadOnlyDictionary<EClassId, ENode> ExtractMulti(EGraph graph, IReadOnlyList<EClassId> roots)
    {
        var choice = ChooseCheapestNodes(graph);
        foreach (var root in roots)
            if (!choice.ContainsKey(graph.Find(root)))
                throw new InvalidOperationException($"No finite-cost extraction exists for root {graph.Find(root)}.");
        return choice;
    }

    private IReadOnlyDictionary<EClassId, ENode> ChooseCheapestNodes(EGraph graph)
    {
        var (costs, cheapest) = CostFixpoint(graph);
        var chosen = _policy != ExtractionPolicy.Hardening || _hardening is not { } hardening
            ? cheapest
            : Sample(graph, costs, cheapest, hardening);

        return SubstituteChosen(graph, chosen);
    }

    private static IReadOnlyDictionary<EClassId, ENode> SubstituteChosen(
        EGraph graph, IReadOnlyDictionary<EClassId, ENode> chosen)
    {
        Dictionary<EClassId, ENode>? substituted = null;

        foreach (var (cid, nodes) in graph.Classes())
        {
            ENode? carried = null;
            foreach (var node in nodes)
            {
                if (node.Op != ENodeOp.Stored) continue;
                if (carried is { } first)
                    throw new InvalidOperationException(
                        $"Class {cid.Value} holds stored instructions {first.Aux} and {node.Aux}. Something proved "
                        + "them equal but a stored node has one form.");

                carried = node;
            }

            if (carried is not { } only) continue;
            if (!chosen.TryGetValue(cid, out var current) || current.Equals(only)) continue;

            substituted ??= new Dictionary<EClassId, ENode>(chosen);
            substituted[cid] = only;
        }

        return substituted ?? chosen;
    }

    private (Dictionary<EClassId, double> Costs, Dictionary<EClassId, ENode> Choice) CostFixpoint(
        EGraph graph)
    {
        var classes = graph.Classes();
        Dictionary<EClassId, double> best = [];
        Dictionary<EClassId, ENode> choice = [];

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (cid, nodes) in classes)
            foreach (var node in nodes)
            {
                if (IsRefused(graph, cid, node, nodes)) continue;

                var total = _cost.NodeCost(node);
                var costed = true;
                foreach (var child in node.Children)
                    if (best.TryGetValue(graph.Find(child), out var childCost))
                    {
                        total += childCost;
                    }
                    else
                    {
                        costed = false;
                        break;
                    }

                if (!costed) continue;
                if (!best.TryGetValue(cid, out var current) || total < current)
                {
                    best[cid] = total;
                    choice[cid] = node;
                    changed = true;
                }
            }
        }

        return (best, choice);
    }

    private Dictionary<EClassId, ENode> Sample(
        EGraph graph,
        Dictionary<EClassId, double> costs,
        Dictionary<EClassId, ENode> cheapest,
        HardeningContext hardening)
    {
        var depth = ClassDepth.Compute(graph);
        var reachability = ClassReachability.Compute(graph);
        var classes = graph.Classes();
        var budget = Math.Max(1.0, hardening.Budget);

        List<EClassId> order =
        [
            .. costs.Keys
                .Where(depth.ContainsKey)
                .OrderBy(cid => depth[cid])
                .ThenBy(cid => cid.Value)
        ];

        var choice = new Dictionary<EClassId, ENode>(cheapest);

        for (var ordinal = 0; ordinal < order.Count; ordinal++)
        {
            var cid = order[ordinal];

            List<(ENode Node, double Total)> candidates = [];
            foreach (var node in classes[cid])
            {
                if (!reachability.IsAdmissible(node, cid, graph)) continue;
                if (IsRefused(graph, cid, node, classes[cid])) continue;

                var total = _cost.NodeCost(node);
                var costed = true;
                foreach (var child in node.Children)
                    if (costs.TryGetValue(graph.Find(child), out var childCost))
                    {
                        total += childCost;
                    }
                    else
                    {
                        costed = false;
                        break;
                    }

                if (costed) candidates.Add((node, total));
            }

            if (candidates.Count <= 1) continue;

            candidates.Sort(static (x, y) => CompareNodes(x.Node, y.Node));

            var floor = candidates.Min(c => c.Total);
            var ceiling = floor * budget;
            List<(ENode Node, double Total)> admissible = [.. candidates.Where(c => c.Total <= ceiling)];
            if (admissible.Count <= 1) continue;

            // The cheapest member of an expanded class is the form the expansion replaced. It is skipped unless no
            // other member is admissible.
            if (graph.IsExpanded(cid))
            {
                List<(ENode Node, double Total)> dearer = [.. admissible.Where(one => one.Total > floor)];
                if (dearer.Count > 0) admissible = dearer;
            }

            choice[cid] = Draw(admissible,
                hardening.Keys.ExtractionDiversifier(
                    new SiteId(hardening.MethodProgramIndex, ordinal), hardening.Variant));
        }

        return choice;
    }

    private static bool IsRefused(EGraph graph, EClassId cid, ENode node, List<ENode> nodes)
    {
        if (node.Op != ENodeOp.Const || node.Children.Length != 0) return false;
        if (!graph.IsComputed(cid)) return false;

        foreach (var other in nodes)
            if (other.Op != ENodeOp.Const || other.Children.Length != 0)
                return true;

        return false;
    }

    private static ENode Draw(List<(ENode Node, double Total)> admissible, ReadOnlySpan<byte> siteKey)
    {
        var index = BinaryPrimitives.ReadUInt64LittleEndian(siteKey) % (ulong)admissible.Count;
        return admissible[(int)index].Node;
    }

    private static int CompareNodes(ENode a, ENode b)
    {
        var c = ((int)a.Op).CompareTo((int)b.Op);
        if (c != 0) return c;
        c = a.Aux.CompareTo(b.Aux);
        if (c != 0) return c;
        c = ((int)a.Constant.Tag).CompareTo((int)b.Constant.Tag);
        if (c != 0) return c;
        c = a.Constant.RawBits().CompareTo(b.Constant.RawBits());
        if (c != 0) return c;
        c = a.Children.Length.CompareTo(b.Children.Length);
        if (c != 0) return c;
        for (var i = 0; i < a.Children.Length; i++)
        {
            c = a.Children[i].Value.CompareTo(b.Children[i].Value);
            if (c != 0) return c;
        }

        return 0;
    }
}
