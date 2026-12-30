using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;
using Echo.Ast;

namespace CyutieVM.Core.Passes;

internal sealed class JumpThreadingRun
{
    private readonly EchoCfg _cfg;
    private readonly IReadOnlyDictionary<SsaValue, InstructionExpression<CilInstruction>> _defExpressions;
    private readonly HashSet<Block> _ehBlocks;
    private readonly SsaContext _ssa;

    public JumpThreadingRun(EchoCfg cfg, SsaContext ssa)
    {
        _cfg = cfg;
        _ssa = ssa;
        _ehBlocks = CollectEhBlocks(cfg);
        _defExpressions = BuildDefExpressions(cfg, ssa);
    }

    public bool Run()
    {
        var changed = false;

        // RemoveEdge prunes blocks from the graph. Iterate a copy and check that each block is still live.
        foreach (var block in _cfg.Blocks.ToList())
        {
            if (!_cfg.Blocks.Contains(block))
                continue;
            if (TryThread(block))
                changed = true;
        }

        if (changed && !VerifyPhiAlignment())
            throw new UnsupportedIlException(null,
                "JumpThreading left a phi mis-aligned with its block's predecessors. The compiler refuses to emit a "
                + "possibly miscompiled method.");

        return changed;
    }

    private bool TryThread(Block block)
    {
        if (!TryReadConditional(block, out var conditionB, out var whenTrueB, out var whenFalseB))
            return false;
        if (ReferenceEquals(whenTrueB, whenFalseB))
            return false;

        // The dominator tree is not recomputed after edge removals. Removing an edge only adds dominance and this code
        // only reads dominance positively.
        var dom = _cfg.Dominators;

        var a = dom.ImmediateDominator(block);
        while (true)
        {
            if (!ReferenceEquals(a, block)
                && TryReadConditional(a, out var conditionA, out var whenTrueA, out var whenFalseA)
                && ReferenceEquals(conditionA, conditionB))
            {
                bool? known = null;
                if (ArmForces(dom, a, whenTrueA, block))
                    known = true;
                else if (ArmForces(dom, a, whenFalseA, block))
                    known = false;

                if (known is bool isTrue)
                {
                    var keep = isTrue ? whenTrueB : whenFalseB;
                    var dead = isTrue ? whenFalseB : whenTrueB;
                    if (ReferenceEquals(keep, dead))
                        return false;

                    if (!EhSafe(a, block, whenTrueB, whenFalseB, dead))
                        return false;

                    // SSA here cannot drop a phi source. An edge whose removal would strand one is kept.
                    if (WouldStrandLivePhi(block, dead))
                        return false;

                    return _cfg.RemoveEdge(block, dead);
                }
            }

            var next = dom.ImmediateDominator(a);
            if (ReferenceEquals(next, a))
                return false;
            a = next;
        }
    }

    private bool ArmForces(BlockDominators dom, Block a, Block arm, Block target)
    {
        if (!dom.Dominates(arm, target))
            return false;
        var preds = arm.Predecessors;
        return preds.Count == 1 && ReferenceEquals(preds[0], a);
    }

    private bool EhSafe(Block a, Block block, Block whenTrue, Block whenFalse, Block dead)
    {
        if (_ehBlocks.Count == 0)
            return true;

        if (_ehBlocks.Contains(a) || _ehBlocks.Contains(block)
                                 || _ehBlocks.Contains(whenTrue) || _ehBlocks.Contains(whenFalse))
            return false;

        // The forward cone of the pruned arm over-approximates what RemoveEdge might drop. Refuse if it touches an EH
        // block.
        return !BlockReachability.ForwardTouches(dead, _ehBlocks);
    }

    private bool TryReadConditional(Block block, out SsaValue condition, out Block whenTrue, out Block whenFalse)
    {
        condition = null!;
        whenTrue = block;
        whenFalse = block;

        if (block.Successors.Count != 2)
            return false;

        foreach (var stmt in block.Statements)
        {
            if (stmt is not ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> branch
                })
                continue;
            var op = branch.Instruction.OpCode.Code;
            if (op is not (CilCode.Brtrue or CilCode.Brfalse))
                continue;
            if (branch.Instruction.Operand is not ICilLabel label)
                return false;
            if (branch.Arguments is not [InstructionExpression<CilInstruction> conditionExpr])
                return false;

            var value = _ssa.ReachingDefinition(conditionExpr.Instruction);
            if (value is null)
                return false;

            // Resolving copies to their root lets two branches that test copies of one value correlate.
            value = ResolveRoot(value);

            var targetBlock = block.Successors.FirstOrDefault(s => s.Offset == label.Offset);
            if (targetBlock is null)
                return false;
            var otherBlock = block.Successors.FirstOrDefault(s => !ReferenceEquals(s, targetBlock));
            if (otherBlock is null)
                return false;

            (whenTrue, whenFalse) = op is CilCode.Brtrue ? (targetBlock, otherBlock) : (otherBlock, targetBlock);
            condition = value;
            return true;
        }

        return false;
    }

    private bool WouldStrandLivePhi(Block b, Block dead)
    {
        var without = Reachable(b, dead);
        if (!without.Contains(dead))
            return false;

        // A phi in the surviving block that still names B as a source is misaligned.
        return _ssa.PhisAt(dead).Any(phi => phi.NamesPredecessor(b));
    }

    private HashSet<Block> Reachable(Block excludeFrom, Block excludeTo)
    {
        return BlockReachability.Forward(BlockReachability.AbnormalRoots(_cfg).Prepend(_cfg.Dominators.Root), excludeFrom, excludeTo);
    }

    private SsaValue ResolveRoot(SsaValue value)
    {
        var guard = new HashSet<SsaValue>();
        while (guard.Add(value)
               && _defExpressions.TryGetValue(value, out var store)
               && store.Arguments is [InstructionExpression<CilInstruction> rhs]
               && _ssa.ReachingDefinition(rhs.Instruction) is { } source)
            value = source;
        return value;
    }

    private static IReadOnlyDictionary<SsaValue, InstructionExpression<CilInstruction>> BuildDefExpressions(
        EchoCfg cfg, SsaContext ssa)
    {
        return new StoreDefinitionAnalysis().Compute(cfg, ssa).DefiningExpression;
    }

    private static HashSet<Block> CollectEhBlocks(EchoCfg cfg)
    {
        var blocks = new HashSet<Block>();
        foreach (var region in cfg.ExceptionHandlers)
        {
            foreach (var b in region.ProtectedBlocks)
                blocks.Add(b);
            foreach (var handler in region.Handlers)
            {
                foreach (var b in handler.HandlerBlocks)
                    blocks.Add(b);
                if (handler.FilterBlocks is { } filter)
                    foreach (var b in filter)
                        blocks.Add(b);
            }
        }

        return blocks;
    }

    private bool VerifyPhiAlignment()
    {
        foreach (var succ in _cfg.Blocks)
        {
            var phis = _ssa.PhisAt(succ);
            if (phis.Count == 0)
                continue;
            var livePreds = new HashSet<Block>(succ.Predecessors);
            foreach (var phi in phis)
            {
                foreach (var pred in livePreds)
                    if (!phi.NamesPredecessor(pred))
                        return false;
                foreach (var (pred, _) in phi.Sources)
                    if (!livePreds.Contains(pred))
                        return false;
            }
        }

        return true;
    }
}
