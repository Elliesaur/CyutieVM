using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Passes;

/// <summary>Replaces a diamond or triangle whose arms only compute with selects in the head block.</summary>
internal sealed class IfConversion : IPass
{
    public string Name => "IfConversion";

    public bool Run(EchoCfg cfg, SsaContext ssa)
    {
        var reader = new DiamondReader(cfg, ssa);
        var next = FirstFreeOffset(cfg);
        var changed = false;

        // A conversion can make the head or a block entering it convertible. Each one removes a block and that bounds
        // the sweeps.
        for (var converted = true; converted;)
        {
            converted = false;
            HashSet<Block> live = new(cfg.Blocks);
            foreach (var head in cfg.Blocks.ToList())
            {
                if (!live.Contains(head) || reader.Read(head, out var diamond) is null || diamond is null) continue;

                Convert(cfg, ssa, diamond, ref next);
                foreach (var removed in diamond.Arms.Concat(diamond.InnerHeads))
                    live.Remove(removed);

                if (Absorbable(cfg, head, diamond.Join))
                {
                    head.Replace([.. head.Segments, .. diamond.Join.Segments]);
                    cfg.MergeBlocks(head, diamond.Join);
                    ssa.RecordMerge(head, diamond.Join);
                    live.Remove(diamond.Join);
                }

                converted = true;
                changed = true;
            }
        }

        return changed;
    }

    private static void Convert(EchoCfg cfg, SsaContext ssa, ConvertibleDiamond diamond, ref int next)
    {
        var head = diamond.Head;

        // The operands of the branch become assignments in its place. A chain of heads is tested by one new branch.
        var branch = diamond.Branch;
        List<Expression<CilInstruction>> operands;
        if (diamond.Chain.IsSingle)
        {
            operands = [.. branch.Arguments];
            branch.Arguments.Clear();
        }
        else
        {
            operands = [diamond.Chain.Condition.Express(ref next)];
            branch = new InstructionExpression<CilInstruction>(
                new CilInstruction(next++, CilOpCodes.Brtrue, null), []);
        }

        List<Statement<CilInstruction>> assignments = [];
        List<IVariable> conditions = [];
        for (var i = 0; i < operands.Count; i++)
        {
            var variable = new SyntheticVariable(branch.Instruction.Offset, i, SyntheticVariableKind.StackIntermediate);
            assignments.Add(new AssignmentStatement<CilInstruction>(variable, operands[i]));
            conditions.Add(variable);
        }

        List<Statement<CilInstruction>> stores = [];
        List<SelectedPhi> selected = [];
        foreach (var phi in diamond.Merges)
        {
            var taken = phi.IncomingFrom(diamond.TakenEntry);
            var fallThrough = phi.IncomingFrom(diamond.FallThroughEntry);
            var arm = DiamondReader.IsDefinedIn(taken, diamond.Arms) ? taken : fallThrough;
            var defining = ssa.DefinedBy.First(pair => ReferenceEquals(pair.Value, arm)).Key;
            var store = new CilInstruction(next++, defining.OpCode, defining.Operand);

            stores.Add(new ExpressionStatement<CilInstruction>(new InstructionExpression<CilInstruction>(
                store, conditions.Select(variable => new VariableExpression<CilInstruction>(variable)))));
            selected.Add(new SelectedPhi(phi.Result, taken, fallThrough, store, branch));
        }

        // Drops the branch from the end of the head's last run.
        List<IReadOnlyList<Statement<CilInstruction>>> segments = [.. head.Segments];
        var last = segments.FindLastIndex(segment => segment.Count > 0);
        segments[last] = [.. segments[last].Take(segments[last].Count - 1)];
        segments.AddRange(diamond.Chain.Body);
        segments.Add(assignments);
        segments.AddRange(diamond.ArmBody);
        segments.Add(stores);

        head.Replace(segments);
        cfg.CollapseBranch(head, [.. diamond.Arms, .. diamond.InnerHeads], diamond.Join);
        ssa.RecordConvertedDiamond(
            new ConvertedDiamond(head, selected),
            [.. diamond.Merges, .. diamond.Unread],
            [.. diamond.Arms, .. diamond.InnerHeads]);
    }

    private static bool Absorbable(EchoCfg cfg, Block head, Block join)
    {
        return join.Predecessors is [var only]
               && ReferenceEquals(only, head)
               && !ReferenceEquals(join, cfg.Dominators.Root)
               && join.Phis.Count == 0
               && join.Statements.LastOrDefault() is not ExpressionStatement<CilInstruction>
               {
                   Expression: InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Switch }
               };
    }

    private static int FirstFreeOffset(EchoCfg cfg)
    {
        return cfg.Blocks
            .SelectMany(block => block.Statements)
            .SelectMany(statement => statement.GetAllNodes())
            .OfType<InstructionExpression<CilInstruction>>()
            .Select(expression => expression.Instruction.Offset + 1)
            .DefaultIfEmpty(0)
            .Max();
    }
}
