using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extensions;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Compile.Residue;

internal sealed class ResidueFlow : ISsaAnalysis<ResidueFact>
{
    private static readonly HashSet<ResidueSource> EmptySources = [];

    private readonly IReadOnlyDictionary<Block, IReadOnlyDictionary<EClassId, ENode>> _nodes;
    private readonly IReadOnlySet<Block> _headers;
    private readonly LoweredMethod _lowered;

    public ResidueFlow(
        LoweredMethod lowered, IReadOnlyDictionary<Block, IReadOnlyDictionary<EClassId, ENode>> chosen)
    {
        _lowered = lowered;
        _nodes = chosen;
        _headers = LoopHeaders(lowered.Order);
        Transfers = [.. Enumerable.Range(0, lowered.Order.Count).Select(index => new BlockTransfer(this, index))];
    }

    public ResidueFact Top => ResidueFact.Empty;

    public IReadOnlyList<ISsaTransfer<ResidueFact>> Transfers { get; }

    public ResidueFact Meet(ResidueFact left, ResidueFact right)
    {
        HashSet<ResidueSource> sources = [.. left.Sources];
        sources.UnionWith(right.Sources);

        return new ResidueFact(sources, left.GrowsInLoop || right.GrowsInLoop);
    }

    public bool Equal(ResidueFact left, ResidueFact right)
    {
        return left.GrowsInLoop == right.GrowsInLoop && left.Sources.SetEquals(right.Sources);
    }

    public bool Grows(ResidueFact held, ResidueFact next)
    {
        return held.Sources.IsSubsetOf(next.Sources) && (!held.GrowsInLoop || next.GrowsInLoop);
    }

    public ResidueFact AtPhi(SsaPhi phi, ResidueFact met)
    {
        var absorbs = met.GrowsInLoop || _headers.Contains(phi.Header) && met.Sources.Any(source => source.IsInput);

        return absorbs == met.GrowsInLoop ? met : new ResidueFact(met.Sources, absorbs);
    }

    public ResidueCensus Census(SsaFacts<ResidueFact> facts)
    {
        HashSet<ResidueSource> everything = [];
        foreach (var (_, held) in facts.All) everything.UnionWith(held.Sources);

        List<ComparedResidue> compares = [];
        List<ComputedResidue> computed = [];
        for (var index = 0; index < _lowered.Order.Count; index++)
            Read(index, facts, compares, computed, everything);

        return new ResidueCensus(compares, computed);
    }

    private void Read(
        int index,
        SsaFacts<ResidueFact> facts,
        List<ComparedResidue>? compares,
        List<ComputedResidue>? computed,
        IReadOnlySet<ResidueSource> everything)
    {
        var block = _lowered.Order[index];
        var code = _lowered.BlockCodes[block];
        var graph = code.Graph;
        var nodes = _nodes[block];

        Dictionary<EClassId, (HashSet<ResidueSource> Sources, bool Stored)> arrivals = [];
        foreach (var (value, input) in code.Inputs)
        {
            var at = graph.Find(input);
            var known = facts.All.TryGetValue(value, out var held) ? held : ResidueFact.Empty;

            if (!arrivals.TryGetValue(at, out var arrived))
                arrivals[at] = (new HashSet<ResidueSource>(known.Sources), known.GrowsInLoop);
            else
            {
                arrived.Sources.UnionWith(known.Sources);
                arrivals[at] = (arrived.Sources, arrived.Stored || known.GrowsInLoop);
            }
        }

        Dictionary<EClassId, (HashSet<ResidueSource> Sources, bool Stored)> read = [];
        HashSet<EClassId> reading = [];

        (HashSet<ResidueSource> Sources, bool Stored) Walk(EClassId id)
        {
            var at = graph.Find(id);
            if (read.TryGetValue(at, out var already)) return already;

            // A chosen graph is acyclic. This only guards against a cycle in a graph other than the one that ships.
            if (!reading.Add(at)) return ([], false);

            HashSet<ResidueSource> sources = [];
            var carried = false;
            if (arrivals.TryGetValue(at, out var arrived))
            {
                sources.UnionWith(arrived.Sources);
                carried |= arrived.Stored;
            }

            if (nodes.TryGetValue(at, out var node))
            {
                if (Reads(node.Op) is { } kind)
                    sources.Add(kind == ResidueSourceKind.Argument
                        ? new ResidueSource(kind, -1, node.Aux)
                        : new ResidueSource(kind, index, at.Value));

                // The last child of an ordered node is its place in the effect chain and not a value it reads.
                // Following the chain would make everything depend on everything.
                var operands = node.Children.Length - (node.Op.OrderedByLastChild() ? 1 : 0);
                for (var operand = 0; operand < operands; operand++)
                {
                    var (childSources, childStored) = Walk(node.Children[operand]);
                    sources.UnionWith(childSources);
                    carried |= childStored;
                }

                var inputs = sources.Count(source => source.IsInput);
                if (node.Op == ENodeOp.Cmp)
                    compares?.Add(new ComparedResidue(block.Offset, inputs,
                        sources.Count(source => !source.IsInput), carried, node.Aux,
                        arrivals.Values.Any(arrival =>
                            arrival.Sources.Count > 0 && !arrival.Sources.Overlaps(sources)),
                        everything.Any(source => !sources.Contains(source)),
                        everything.Any(source =>
                            source.Kind == ResidueSourceKind.Argument && !sources.Contains(source))));

                // A leaf is an input of the attacker or a part of the artifact and is not counted.
                else if (node.Op.ProducesValue() && node.Children.Length > 0)
                    computed?.Add(new ComputedResidue(block.Offset, node.Op.ToString(), inputs, carried));
            }

            reading.Remove(at);
            read[at] = (sources, carried);

            return (sources, carried);
        }

        foreach (var root in BlockRoots.ForExtraction(code)) Walk(root);

        foreach (var (value, output) in code.Outputs)
        {
            // A phi's fact merges its sources. The block that contains it sees it only as a leaf.
            if (value.IsPhi) continue;

            var (sources, carried) = Walk(output);
            facts.Set(value, new ResidueFact(new HashSet<ResidueSource>(sources), carried));
        }
    }

    private static HashSet<Block> LoopHeaders(IReadOnlyList<Block> order)
    {
        HashSet<Block> headers = [];
        foreach (var block in order)
        foreach (var predecessor in block.Predecessors)
            if (BlockReachability.Reaches(block, predecessor))
            {
                headers.Add(block);
                break;
            }

        return headers;
    }

    private static ResidueSourceKind? Reads(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Param => ResidueSourceKind.Argument,
            ENodeOp.Load => ResidueSourceKind.Cell,
            ENodeOp.Syscall => ResidueSourceKind.HostCall,
            ENodeOp.Call or ENodeOp.CallVirt => ResidueSourceKind.Callee,
            ENodeOp.ExceptionObject or ENodeOp.ExceptionKey => ResidueSourceKind.Fault,
            _ => null
        };
    }

    private sealed class BlockTransfer : ISsaTransfer<ResidueFact>
    {
        private readonly ResidueFlow _flow;
        private readonly int _index;

        public BlockTransfer(ResidueFlow flow, int index)
        {
            _flow = flow;
            _index = index;
            Reads = [.. flow._lowered.BlockCodes[flow._lowered.Order[index]].Inputs.Keys];
        }

        public IReadOnlyCollection<SsaValue> Reads { get; }

        public void Run(SsaFacts<ResidueFact> facts)
        {
            _flow.Read(_index, facts, null, null, EmptySources);
        }
    }
}
