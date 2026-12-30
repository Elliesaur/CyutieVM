using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Select.Lowering;
using EClassId = CyutieVM.Core.EGraph.EClassId;
using ENode = CyutieVM.Core.EGraph.ENode;

namespace CyutieVM.Core.Select.Instructions;

// Emits a block twice and enters one copy through a computed address. Both copies are planned before anything is
// written to detect a plan that fails.
internal sealed partial class CfgCodeGenerator
{
    private const int Copies = 2;

    private readonly List<int> _copyStarts = [];

    private HashSet<Block>? _covered;

    private BlockPlan Plan(Block block, BlockCode bc, int variant)
    {
        var successors = block.Successors;

        var roots = BlockRoots.ForExtraction(bc);
        var choices = Extracting(variant).ExtractMulti(bc.Graph, roots);

        // Extraction can still pick a form whose flags no longer depend on the operands. Such a comparison is rejected
        // before anything is written.
        ComparisonVariance.Refuse(
            bc.Graph, choices, roots, $"{_named} block IL_{block.Offset:X4}",
            bc.CompareBranch is { } compareBranch && DecidedBranches.Decided(compareBranch.Branch)
                ? bc.Graph.Find(compareBranch.Compare)
                : null,
            bc.ConstantDifferences);

        // A compare condition stays in the flags and is emitted just before the jump.
        var conditional = successors.Count == 2 ? _terminators.ReadConditional(block, bc, choices) : null;

        // A condition tested as a value is homed like any other output.
        var conditionValue = conditional is { Compare: not null } ? conditional.Condition : null;

        // A switch with one case and a default also has two successors and a two-way condition is tried first. The
        // switch index stays in the outputs.
        var sw = conditional is null && successors.Count >= 2
            ? _terminators.ReadSwitch(block, bc, value => HomeOf(value) is not null)
            : null;

        var outputs = new List<(SsaValue Value, EClassId Class)>();
        foreach (var homed in BlockRoots.Homed(bc))
            if (conditionValue is null || !ReferenceEquals(homed.Value, conditionValue))
                outputs.Add(homed);

        var visited = new HashSet<EClassId>();
        var bodyRoots = new List<EClassId> { bc.Graph.Find(bc.Effect) };
        foreach (var (_, c) in outputs) bodyRoots.Add(bc.Graph.Find(c));
        if (bc.ReturnValue is { } returned) bodyRoots.Add(bc.Graph.Find(returned));
        if (bc.RaiseValue is { } raised) bodyRoots.Add(bc.Graph.Find(raised));
        if (bc.RaiseMaskValue is { } raisedMask) bodyRoots.Add(bc.Graph.Find(raisedMask));
        if (bc.TailTransfer is { } transfer)
            foreach (var argument in transfer.Arguments)
                bodyRoots.Add(bc.Graph.Find(argument));
        var bodySchedule = _scheduler.ScheduleMulti(choices, bodyRoots, visited, bodyRoots[0]);

        // A compare that the body also uses as a value has stale flags at the jump. The branch then tests the
        // materialised 0 or 1.
        var shared = conditional is { Compare: { } sharedCompare } && visited.Contains(sharedCompare.Comparison);
        var condSchedule = conditional is { Compare: { } scheduled } && !shared
            ? _scheduler.ScheduleMulti(choices, [scheduled.Comparison], visited, null)
            : [];

        // The value a shared compare terminator tests again. It is a temporary of the block and only the terminator
        // reads it.
        ENode? sharedConditionNode = null;
        if (shared && conditional?.Condition is { } sharedCondition
                   && bc.Outputs.TryGetValue(sharedCondition, out var sharedConditionClass))
            sharedConditionNode = choices[bc.Graph.Find(sharedConditionClass)];

        var allNodes = new List<ENode>(bodySchedule.Count + condSchedule.Count);
        allNodes.AddRange(bodySchedule);
        allNodes.AddRange(condSchedule);

        var (registers, spillSlots) = AllocateBlock(block, bc, choices, outputs, allNodes, sharedConditionNode);

        // Falls back if a computation reads a register that an earlier sibling overwrote.
        ValidateEmissionOrder(block, allNodes, choices, bc.Graph, registers);

        return new BlockPlan(choices, conditional, sw, outputs, bodySchedule, condSchedule, shared,
            sharedConditionNode, allNodes, registers, spillSlots);
    }

    private Extractor Extracting(int variant)
    {
        if (variant == 0 || _hardening is not { } hardening) return _extractor;

        return new Extractor(_costs, _extraction, hardening with { Variant = variant });
    }

    private bool EmitDispersed(Block block, BlockCode bc)
    {
        if (!Covered().Contains(block)) return false;

        var plans = new BlockPlan[Copies];
        plans[0] = Plan(block, bc, 0);
        for (var copy = 1; copy < Copies; copy++)
            plans[copy] = TryPlan(block, bc, copy) ?? plans[0];

        // The dispatcher uses the scratch floor of the copies to stay clear of registers that a copy reads or a
        // successor expects.
        _gen.BeginCfgBlock(plans[0].Choices, plans[0].Registers, plans[0].SpillSlots,
            BlockScratchFloor(block, plans[0].Switch));
        _gen.ResetScratch();

        if (SelectorRegister(block) is not { } selector || !_gen.ScratchAvailable(CodeGenerator.DispatchRegisters))
        {
            EmitPlanned(block, bc, plans[0]);
            return true;
        }

        var dispatch = _gen.EmitCopyDispatch(selector);

        var starts = new int[Copies];
        for (var copy = 0; copy < Copies; copy++)
        {
            starts[copy] = _gen.CodeCount;
            _copyStarts.Add(starts[copy]);
            EmitPlanned(block, bc, plans[copy]);
        }

        _gen.CfgDeclareCopies(starts);

        _gen.CfgResolveCodeAddress(dispatch.Base, starts[0]);
        _gen.CfgResolveLocalDistance(dispatch.Stride, starts[0], starts[1]);

        return true;
    }

    private BlockPlan? TryPlan(Block block, BlockCode bc, int variant)
    {
        try
        {
            return Plan(block, bc, variant);
        }
        catch (UnsupportedIlException)
        {
            return null;
        }
    }

    private byte? SelectorRegister(Block block)
    {
        List<byte> holding = [];
        foreach (var value in _allocation.LiveIn(block))
            if (HomeOf(value) is { IsRegister: true } home && !holding.Contains((byte)home.Index))
                holding.Add((byte)home.Index);

        if (holding.Count == 0) return null;

        holding.Sort();

        return holding[(int)(SeededRandom.Hash(_seed, (ulong)block.Offset) % (ulong)holding.Count)];
    }

    private HashSet<Block> Covered()
    {
        if (_covered is not null) return _covered;

        _covered = [];
        if (_dispersal <= 0) return _covered;

        // A handler descriptor addresses its instructions by index and protected blocks are not duplicated.
        List<Block> eligible = [];
        foreach (var block in _cfg.Blocks)
            if (!ReferenceEquals(block, _entryBlock) && !_finallyBlocks.Contains(block)
                                                     && !_filterBlocks.Contains(block)
                                                     && !_finallyReturns.Contains(block)
                                                     && !_handlerEntries.Contains(block)
                                                     && !_blockProtectingDesc.ContainsKey(block)
                                                     && !Protects(block)
                                                     && SelectorRegister(block) is not null)
                eligible.Add(block);

        eligible.Sort(static (x, y) => x.Offset.CompareTo(y.Offset));

        var draw = SeededRandom.Hash(_seed, (ulong)_cfg.Blocks.Count);
        for (var taken = 0; taken < _dispersal && eligible.Count > 0; taken++)
        {
            var at = (int)(draw % (ulong)eligible.Count);
            _covered.Add(eligible[at]);
            eligible.RemoveAt(at);
            draw = SeededRandom.Hash(draw, (ulong)taken);
        }

        return _covered;
    }

    private bool Protects(Block block)
    {
        foreach (var region in _finallyRegions)
            if (region.Protected.Contains(block))
                return true;

        return false;
    }
}
