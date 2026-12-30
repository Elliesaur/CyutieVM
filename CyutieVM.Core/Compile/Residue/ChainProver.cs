using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Lowering.Terminators;

namespace CyutieVM.Core.Compile.Residue;

internal static class ChainProver
{
    public static ChainSurvey Of(LoweredMethod lowered, Extractor extractor)
    {
        Dictionary<Block, IReadOnlyDictionary<EClassId, ENode>> chosen = [];
        foreach (var block in lowered.Order)
        {
            var code = lowered.BlockCodes[block];
            chosen[block] = extractor.ExtractMulti(code.Graph, BlockRoots.ForExtraction(code));
        }

        var terminators = new TerminatorReader(lowered.Ssa);
        Dictionary<Block, ConditionalTerminator> tests = [];
        foreach (var block in lowered.Order)
        {
            if (block.Successors.Count != 2) continue;

            var terminator = Read(terminators, block, lowered.BlockCodes[block], chosen[block]);
            if (terminator is { Compare.Sense: BranchSense.Equal or BranchSense.NotEqual })
                tests[block] = terminator;
        }

        // Follows the blocks that only jump. A compiler writes one per goto and two tests that fail to the same place
        // reach it through different blocks.
        Dictionary<Block, Block> destinations = [];
        foreach (var block in lowered.Order) destinations[block] = Destination(lowered, block);

        List<PackableChain> chains = [];
        List<ChainRefusal> refusals = [];
        HashSet<Block> taken = [];
        foreach (var block in lowered.Order)
        {
            if (!tests.TryGetValue(block, out var terminator) || taken.Contains(block)) continue;

            foreach (var arm in (Block[])[terminator.WhenTrue, terminator.WhenFalse])
            {
                var fails = destinations[arm];
                var run = Run(tests, taken, destinations, block, fails);
                if (run.Count < 2) continue;

                var proved = Prove(lowered, chosen, tests, destinations, run, fails, refusals);
                if (proved.Count < 2) break;

                foreach (var test in proved) taken.Add(test);
                chains.Add(new PackableChain(proved, fails,
                    PassingSuccessor(tests[proved[^1]], destinations, fails)));
                break;
            }
        }

        return new ChainSurvey(chains, refusals);
    }

    private static ConditionalTerminator? Read(
        TerminatorReader terminators,
        Block block,
        Select.Lowering.BlockCode code,
        IReadOnlyDictionary<EClassId, ENode> chosen)
    {
        try
        {
            return terminators.ReadConditional(block, code, chosen);
        }
        catch (Front.Cil.UnsupportedIlException)
        {
            return null;
        }
    }

    private static List<Block> Run(
        IReadOnlyDictionary<Block, ConditionalTerminator> tests,
        IReadOnlySet<Block> taken,
        IReadOnlyDictionary<Block, Block> destinations,
        Block first,
        Block fails)
    {
        List<Block> run = [first];
        var at = PassingSuccessor(tests[first], destinations, fails);
        while (tests.TryGetValue(at, out var next)
               && !taken.Contains(at)
               && at.Predecessors.Count == 1
               && Fails(next, destinations, fails) is not null)
        {
            run.Add(at);
            at = PassingSuccessor(next, destinations, fails);
        }

        return run;
    }

    private static Block? Fails(
        ConditionalTerminator terminator, IReadOnlyDictionary<Block, Block> destinations, Block fails)
    {
        if (ReferenceEquals(destinations[terminator.WhenTrue], fails)) return terminator.WhenTrue;

        return ReferenceEquals(destinations[terminator.WhenFalse], fails) ? terminator.WhenFalse : null;
    }

    private static Block PassingSuccessor(
        ConditionalTerminator terminator, IReadOnlyDictionary<Block, Block> destinations, Block fails)
    {
        return ReferenceEquals(destinations[terminator.WhenTrue], fails)
            ? terminator.WhenFalse
            : terminator.WhenTrue;
    }

    private static Block Destination(LoweredMethod lowered, Block from)
    {
        HashSet<Block> seen = [];
        var at = from;
        while (seen.Add(at) && at.Successors.Count == 1)
        {
            var code = lowered.BlockCodes[at];
            if (code.Raises || code.ReturnValue is not null || code.RaiseValue is not null
                || code.TailTransfer is not null)
                break;

            var forwards = true;
            foreach (var (value, _) in code.Outputs) forwards &= code.Inputs.ContainsKey(value);
            if (!forwards) break;

            at = at.Successors[0];
        }

        return at;
    }

    private static List<Block> Prove(
        LoweredMethod lowered,
        IReadOnlyDictionary<Block, IReadOnlyDictionary<EClassId, ENode>> chosen,
        IReadOnlyDictionary<Block, ConditionalTerminator> tests,
        IReadOnlyDictionary<Block, Block> destinations,
        IReadOnlyList<Block> run,
        Block fails,
        List<ChainRefusal> refusals)
    {
        List<Block> proved = [run[0]];
        for (var index = 1; index < run.Count; index++)
        {
            var reason = GetNotHoistableReason(lowered.BlockCodes[run[index]], chosen[run[index]],
                             tests[run[index]])
                         ?? GetDistinguishableReason(lowered, destinations, run[0], run[index], fails);
            if (reason is not null)
            {
                refusals.Add(new ChainRefusal(run[index].Offset, reason));
                break;
            }

            proved.Add(run[index]);
        }

        return proved;
    }

    private static string? GetDistinguishableReason(
        LoweredMethod lowered,
        IReadOnlyDictionary<Block, Block> destinations,
        Block first,
        Block test,
        Block fails)
    {
        foreach (var phi in lowered.Ssa.PhisAt(fails))
        {
            SsaValue? fromFirst = null;
            SsaValue? fromTest = null;
            foreach (var (predecessor, incoming) in phi.Sources)
            {
                if (Reaches(destinations, first, predecessor)) fromFirst = incoming;
                if (Reaches(destinations, test, predecessor)) fromTest = incoming;
            }

            if (fromFirst is not null && fromTest is not null && !ReferenceEquals(fromFirst, fromTest))
                return "the failure reads which test did not hold";
        }

        return null;
    }

    private static bool Reaches(
        IReadOnlyDictionary<Block, Block> destinations, Block test, Block predecessor)
    {
        if (ReferenceEquals(test, predecessor)) return true;

        foreach (var successor in test.Successors)
        {
            var at = successor;
            HashSet<Block> seen = [];
            while (seen.Add(at) && !ReferenceEquals(at, destinations[successor]))
            {
                if (ReferenceEquals(at, predecessor)) return true;

                at = at.Successors[0];
            }

            if (ReferenceEquals(at, predecessor)) return true;
        }

        return false;
    }

    private static string? GetNotHoistableReason(
        Select.Lowering.BlockCode code,
        IReadOnlyDictionary<EClassId, ENode> chosen,
        ConditionalTerminator terminator)
    {
        if (code.Raises || code.RaiseValue is not null) return "it raises";
        if (code.ReturnValue is not null) return "it returns";
        if (code.TailTransfer is not null) return "it transfers out of the method";

        foreach (var (value, _) in code.Outputs)
            if (!code.Inputs.ContainsKey(value) && !ReferenceEquals(value, terminator.Condition))
                return "it leaves a value something else reads";

        foreach (var op in Reachable(code, chosen))
            switch (op)
            {
                case ENodeOp.Store:
                    return "it writes to memory";
                case ENodeOp.Call or ENodeOp.CallVirt:
                    return "it calls";
                case ENodeOp.Syscall:
                    return "it crosses out";
                case ENodeOp.RaiseIf or ENodeOp.NullCheck or ENodeOp.BoundsCheck or ENodeOp.CastCheck:
                    return "it guards and running it out of turn can fault";

                // A division or a checked operation can fault without a guard node.
                case ENodeOp.Div or ENodeOp.Rem or ENodeOp.DivUn or ENodeOp.RemUn:
                    return "it divides and running it out of turn can fault";
                case ENodeOp.AddOvf or ENodeOp.SubOvf or ENodeOp.MulOvf:
                    return "it is checked and running it out of turn can fault";
            }

        return null;
    }

    private static IEnumerable<ENodeOp> Reachable(
        Select.Lowering.BlockCode code, IReadOnlyDictionary<EClassId, ENode> chosen)
    {
        HashSet<EClassId> seen = [];
        Stack<EClassId> pending = new(BlockRoots.ForExtraction(code));
        while (pending.Count > 0)
        {
            var at = code.Graph.Find(pending.Pop());
            if (!seen.Add(at) || !chosen.TryGetValue(at, out var node)) continue;

            yield return node.Op;

            foreach (var child in node.Children) pending.Push(child);
        }
    }
}
