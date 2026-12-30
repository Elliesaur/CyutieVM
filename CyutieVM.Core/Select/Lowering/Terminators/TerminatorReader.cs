using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering.Terminators;

internal sealed class TerminatorReader
{
    private readonly SsaContext _ssa;

    public TerminatorReader(SsaContext ssa)
    {
        _ssa = ssa;
    }

    internal ConditionalTerminator? ReadConditional(Block block, BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices)
    {
        // BlockLowerer synthesizes this branch with flags only and no SSA condition.
        if (bc.CompareBranch is { } compareBranch)
        {
            var branchTarget = block.Successors.FirstOrDefault(s => s.Offset == compareBranch.Target.Offset)
                              ?? throw new UnsupportedIlException(compareBranch.Branch,
                                  "The compare-and-branch target is not a successor of its block.");
            var fallThrough = block.Successors.First(s => !ReferenceEquals(s, branchTarget));
            var comparison = ComparisonIn(bc, choices, compareBranch.Compare)
                               ?? throw new UnsupportedIlException(compareBranch.Branch,
                                   "A compare-and-branch's condition is not a comparison.");

            // The branch target stays the true arm and the comparison is negated when needed. Swapping the arms would
            // lose what the branch tests.
            return new ConditionalTerminator(null,
                compareBranch.TakenWhenTrue ? comparison : Negated(comparison),
                branchTarget, fallThrough);
        }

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
                throw new UnsupportedIlException(branch.Instruction,
                    "A conditional branch with no label target is not supported.");
            if (branch.Arguments is not [InstructionExpression<CilInstruction> conditionExpr])
                throw new UnsupportedIlException(branch.Instruction,
                    "A conditional branch whose condition is not a single value is not supported.");

            var condition = _ssa.ReachingDefinition(conditionExpr.Instruction)
                            ?? throw new UnsupportedIlException(branch.Instruction,
                                "The branch condition has no SSA reaching definition (an inlined or address-taken "
                                + "condition).");

            var targetBlock = block.Successors.FirstOrDefault(s => s.Offset == label.Offset)
                              ?? throw new UnsupportedIlException(branch.Instruction,
                                  "The branch target is not a successor of its block.");
            var otherBlock = block.Successors.First(s => !ReferenceEquals(s, targetBlock));

            var (whenTrue, whenFalse) = op is CilCode.Brtrue
                ? (targetBlock, otherBlock)
                : (otherBlock, targetBlock);

            if (bc.Outputs.TryGetValue(condition, out var conditionClass)
                && ComparisonBehind(bc, choices, conditionClass) is { } compared)
                return new ConditionalTerminator(condition,
                    op is CilCode.Brtrue ? compared : Negated(compared),
                    targetBlock, otherBlock);

            return new ConditionalTerminator(condition, null, whenTrue, whenFalse);
        }

        return null;
    }

    private ComparedValues? ComparisonIn(BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices, EClassId comparison)
    {
        var canonical = bc.Graph.Find(comparison);
        var node = choices[canonical];

        return node.Op == ENodeOp.Cmp
            ? new ComparedValues(BranchSenses.Of(node.Aux), node.Children[0], node.Children[1], canonical)
            : null;
    }

    private static ComparedValues Negated(ComparedValues compare)
    {
        return compare with { Sense = BranchSenses.Negated(compare.Sense) };
    }

    private ComparedValues? ComparisonBehind(BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices, EClassId conditionClass)
    {
        if (ComparisonIn(bc, choices, conditionClass) is { } bare)
            return bare;

        var node = choices[bc.Graph.Find(conditionClass)];
        if (node.Op != ENodeOp.SelectOnCompare || node.Children.Length != 4)
            return null;
        if (!IsConst(choices[bc.Graph.Find(node.Children[1])], 1)
            || !IsConst(choices[bc.Graph.Find(node.Children[2])], 0))
            return null;

        return ComparisonIn(bc, choices, node.Children[0]);
    }

    private static bool IsConst(ENode node, long value)
    {
        return node.Op == ENodeOp.Const && node.Constant.Tag == ValueTag.I64 && node.Constant.AsI64() == value;
    }

    /// <summary>Reads a block's <c>switch</c> with case targets in operand order.</summary>
    internal SwitchTerminator? ReadSwitch(
        Block block, BlockCode bc, Func<SsaValue, bool> heldAcrossTheTerminator)
    {
        foreach (var stmt in block.Statements)
        {
            if (stmt is not ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> sw
                })
                continue;
            if (sw.Instruction.OpCode.Code != CilCode.Switch)
                continue;

            if (sw.Instruction.Operand is not IList<ICilLabel> labels)
                throw new UnsupportedIlException(sw.Instruction,
                    "A switch with no case-label-list operand is not supported.");
            if (sw.Arguments is not [InstructionExpression<CilInstruction> indexExpr])
                throw new UnsupportedIlException(sw.Instruction,
                    "A switch whose index is not a single value is not supported.");

            var index = _ssa.ReachingDefinition(indexExpr.Instruction)
                        ?? throw new UnsupportedIlException(sw.Instruction,
                            "The switch index has no SSA reaching definition (an inlined or address-taken value).");
            // The terminator reads the index after the schedule. A register must still hold it then.
            if (!bc.Outputs.ContainsKey(index)
                && (ReferenceEquals(index.DefBlock, block) || !heldAcrossTheTerminator(index)))
                throw new UnsupportedIlException(sw.Instruction,
                    "The switch index is neither one of the block's outputs nor a value that arrived live. Nothing "
                    + "holds it when the terminator runs.");

            var targets = Targets(block, sw.Instruction, labels);

            return new SwitchTerminator(index, targets.CaseTargets, targets.DefaultTarget);
        }

        return null;
    }

    internal SwitchTargets? ReadSwitchTargets(Block block)
    {
        foreach (var stmt in block.Statements)
        {
            if (stmt is not ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> sw
                })
                continue;
            if (sw.Instruction.OpCode.Code != CilCode.Switch)
                continue;

            if (sw.Instruction.Operand is not IList<ICilLabel> labels)
                throw new UnsupportedIlException(sw.Instruction,
                    "A switch with no case-label-list operand is not supported.");

            return Targets(block, sw.Instruction, labels);
        }

        return null;
    }

    private static SwitchTargets Targets(
        Block block, CilInstruction instruction, IList<ICilLabel> labels)
    {
        var caseTargets = new List<Block>(labels.Count);
        foreach (var label in labels)
            caseTargets.Add(block.Successors.FirstOrDefault(s => s.Offset == label.Offset)
                            ?? throw new UnsupportedIlException(instruction,
                                "A switch case target is not a successor of its block."));

        long fallthroughOffset = instruction.Offset + instruction.Size;
        var defaultTarget = block.Successors.FirstOrDefault(s => s.Offset == fallthroughOffset)
                            ?? throw new UnsupportedIlException(instruction,
                                "The switch's default (fallthrough) target is not a successor of its block.");

        return new SwitchTargets(caseTargets, defaultTarget);
    }
}
