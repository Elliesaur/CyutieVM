using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class SccpFlow : ISsaEdgeAnalysis<ConstantFact>
{
    private readonly Dictionary<ISsaTransfer<ConstantFact>, Block> _blocks = [];
    private readonly IReadOnlyDictionary<CilInstruction, SsaValue> _definedBy;
    private readonly SsaContext _ssa;

    public SccpFlow(EchoCfg cfg, SsaContext ssa, StoreDefinitions stores)
    {
        _ssa = ssa;
        _definedBy = stores.DefinedBy;

        var root = cfg.Dominators.Root;
        Entries = [.. cfg.HandlerEdges.Select(edge => edge.To).Prepend(root).Distinct()];

        List<ISsaTransfer<ConstantFact>> transfers = [];
        var entryValues = new EntryTransfer(ssa, cfg.MethodBody.LocalVariables);
        transfers.Add(entryValues);
        _blocks[entryValues] = root;

        foreach (var block in cfg.Blocks)
        {
            var transfer = new BlockTransfer(this, block);
            transfers.Add(transfer);
            _blocks[transfer] = block;
        }

        Transfers = transfers;
    }

    public IReadOnlyList<Block> Entries { get; }

    public ConstantFact Top => ConstantFact.Top;

    public IReadOnlyList<ISsaTransfer<ConstantFact>> Transfers { get; }

    public Block BlockOf(ISsaTransfer<ConstantFact> transfer)
    {
        return _blocks[transfer];
    }

    public ConstantFact Meet(ConstantFact left, ConstantFact right)
    {
        return ConstantFact.Meet(left, right);
    }

    public bool Equal(ConstantFact left, ConstantFact right)
    {
        return ConstantFact.Same(left, right);
    }

    public bool Grows(ConstantFact held, ConstantFact next)
    {
        return held.Kind == ConstantKind.Top || next.Kind == ConstantKind.Bottom;
    }

    public IReadOnlyList<Block> Successors(Block block, SsaFacts<ConstantFact> facts)
    {
        var successors = block.Successors;
        if (successors.Count == 2 && TryReadConditional(block, facts, out var condition, out var taken, out var other))
        {
            if (condition.Kind == ConstantKind.Constant && condition.Value.Tag == ValueTag.I64)
                return [condition.Value.AsI64() != 0 ? taken : other];

            // An unresolved or varying condition prunes neither successor.
            return [taken, other];
        }

        return successors;
    }

    // CIL zero initializes locals and lowering already assumes it. The zero takes the width the stack loads the local
    // at.
    private static ConstantFact EntryFact(SsaValue value, IList<CilLocalVariable> locals)
    {
        if (value.Variable.IsParameter) return ConstantFact.Bottom;

        var type = value.Variable.Index < locals.Count ? locals[value.Variable.Index].VariableType : null;
        return ConstantFact.Const(Value.I64(0), IsInt32(type));
    }

    private static bool IsInt32(TypeSignature? type)
    {
        return CorLibScalars.Of(type) is { IsFloat: false, IsNative: false, Bits: <= 32 };
    }

    private static bool IsControlFlow(CilCode code)
    {
        return code is CilCode.Br or CilCode.Brtrue or CilCode.Brfalse or CilCode.Switch;
    }

    private static bool IsSlotLoad(CilInstruction instruction)
    {
        return instruction.IsLdarg() || instruction.IsLdloc();
    }

    private void CollectReads(Expression<CilInstruction> expression, List<SsaValue> reads)
    {
        if (expression is not InstructionExpression<CilInstruction> instruction) return;

        foreach (var argument in instruction.Arguments)
            CollectReads(argument, reads);

        if (IsSlotLoad(instruction.Instruction) && _ssa.ReachingDefinition(instruction.Instruction) is { } reaching)
            reads.Add(reaching);
    }

    private bool TryReadConditional(
        Block block,
        SsaFacts<ConstantFact> facts,
        out ConstantFact condition,
        out Block whenTrue,
        out Block whenFalse)
    {
        condition = ConstantFact.Bottom;
        whenTrue = block;
        whenFalse = block;

        foreach (var statement in block.Statements)
        {
            if (statement is not ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> branch
                })
                continue;

            var op = branch.Instruction.OpCode.Code;
            var compared = MapComparisonBranch(op);
            if (compared is null && op is not (CilCode.Brtrue or CilCode.Brfalse)) continue;
            if (branch.Instruction.Operand is not ICilLabel label) return false;

            var target = block.Successors.FirstOrDefault(s => s.Offset == label.Offset);
            if (target is null) return false;

            var fallThrough = block.Successors.FirstOrDefault(s => !ReferenceEquals(s, target));
            if (fallThrough is null) return false;

            if (compared is var (comparison, takenWhenItHolds))
            {
                if (branch.Arguments is not [Expression<CilInstruction> left, Expression<CilInstruction> right])
                    return false;

                (whenTrue, whenFalse) = takenWhenItHolds ? (target, fallThrough) : (fallThrough, target);
                condition = EvaluateCompare(comparison, Evaluate(left, facts), Evaluate(right, facts));

                return true;
            }

            if (branch.Arguments is not [Expression<CilInstruction> conditionExpression]) return false;

            (whenTrue, whenFalse) = op is CilCode.Brtrue ? (target, fallThrough) : (fallThrough, target);
            condition = Evaluate(conditionExpression, facts);

            return true;
        }

        return false;
    }

    private ConstantFact Evaluate(Expression<CilInstruction> expression, SsaFacts<ConstantFact> facts)
    {
        return expression is InstructionExpression<CilInstruction> instruction
            ? EvaluateInstruction(instruction, facts)
            : ConstantFact.Bottom;
    }

    private ConstantFact EvaluateInstruction(InstructionExpression<CilInstruction> expression, SsaFacts<ConstantFact> facts)
    {
        var instruction = expression.Instruction;
        if (instruction.IsLdcI4())
            return ConstantFact.Const(Value.I64(Convert.ToInt64(instruction.GetLdcI4Constant())), isInt32: true);
        if (IsSlotLoad(instruction))
            return _ssa.ReachingDefinition(instruction) is { } reaching ? facts.Of(reaching) : ConstantFact.Bottom;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldc_I8:
                return ConstantFact.Const(Value.I64((long) instruction.Operand!), isInt32: false);

            case CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.Div or CilCode.Rem
                or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Shl or CilCode.Shr_Un:
                return expression.Arguments is [Expression<CilInstruction> l, Expression<CilInstruction> r]
                    ? EvaluateBinary(instruction.OpCode.Code, Evaluate(l, facts), Evaluate(r, facts))
                    : ConstantFact.Bottom;

            case CilCode.Not:
                return expression.Arguments is [Expression<CilInstruction> a]
                    ? EvaluateNot(Evaluate(a, facts))
                    : ConstantFact.Bottom;

            case CilCode.Neg:
            {
                if (expression.Arguments is not [Expression<CilInstruction> n]) return ConstantFact.Bottom;

                var negated = Evaluate(n, facts);
                return EvaluateBinary(CilCode.Sub, ConstantFact.Const(Value.I64(0), negated.IsInt32), negated);
            }

            case CilCode.Ceq or CilCode.Clt or CilCode.Cgt or CilCode.Clt_Un or CilCode.Cgt_Un:
                return expression.Arguments is [Expression<CilInstruction> cl, Expression<CilInstruction> cr]
                    ? EvaluateCompare(instruction.OpCode.Code, Evaluate(cl, facts), Evaluate(cr, facts))
                    : ConstantFact.Bottom;

            default:
                return ConstantFact.Bottom;
        }
    }

    private static ConstantFact EvaluateBinary(CilCode op, ConstantFact a, ConstantFact b)
    {
        if (a.Kind == ConstantKind.Bottom || b.Kind == ConstantKind.Bottom) return ConstantFact.Bottom;
        if (a.Kind == ConstantKind.Top || b.Kind == ConstantKind.Top) return ConstantFact.Top;

        var narrow = a.IsInt32 && b.IsInt32;
        return MapBinary(op) is { } mapped
               && ConstEval.TryFoldBinary(mapped, a.Value, b.Value, narrow ? 32 : 64, out var folded)
            ? ConstantFact.Const(folded, narrow)
            : ConstantFact.Bottom;
    }

    private static ConstEvalOp? MapBinary(CilCode op)
    {
        return op switch
        {
            CilCode.Add => ConstEvalOp.Add,
            CilCode.Sub => ConstEvalOp.Sub,
            CilCode.Mul => ConstEvalOp.Mul,
            CilCode.And => ConstEvalOp.And,
            CilCode.Or => ConstEvalOp.Or,
            CilCode.Xor => ConstEvalOp.Xor,
            CilCode.Shl => ConstEvalOp.Shl,
            CilCode.Shr_Un => ConstEvalOp.ShrUn,
            CilCode.Div => ConstEvalOp.Div,
            CilCode.Rem => ConstEvalOp.Rem,
            _ => null
        };
    }

    private static ConstantFact EvaluateNot(ConstantFact a)
    {
        if (a.Kind == ConstantKind.Bottom) return ConstantFact.Bottom;
        if (a.Kind == ConstantKind.Top) return ConstantFact.Top;

        return ConstEval.TryFoldNot(a.Value, out var folded)
            ? ConstantFact.Const(folded, a.IsInt32)
            : ConstantFact.Bottom;
    }

    private static ConstantFact EvaluateCompare(CilCode op, ConstantFact a, ConstantFact b)
    {
        if (a.Kind == ConstantKind.Bottom || b.Kind == ConstantKind.Bottom) return ConstantFact.Bottom;
        if (a.Kind == ConstantKind.Top || b.Kind == ConstantKind.Top) return ConstantFact.Top;

        return MapComparison(op) is { } mapped
               && ConstEval.TryFoldComparison(mapped, a.Value, b.Value, out var folded)
            ? ConstantFact.Const(folded, isInt32: true)
            : ConstantFact.Bottom;
    }

    // A branch on at most or at least is taken when the opposite comparison does not hold.
    private static (CilCode Comparison, bool TakenWhenItHolds)? MapComparisonBranch(CilCode op)
    {
        return op switch
        {
            CilCode.Beq => (CilCode.Ceq, true),
            CilCode.Bne_Un => (CilCode.Ceq, false),
            CilCode.Blt => (CilCode.Clt, true),
            CilCode.Blt_Un => (CilCode.Clt_Un, true),
            CilCode.Bgt => (CilCode.Cgt, true),
            CilCode.Bgt_Un => (CilCode.Cgt_Un, true),
            CilCode.Bge => (CilCode.Clt, false),
            CilCode.Bge_Un => (CilCode.Clt_Un, false),
            CilCode.Ble => (CilCode.Cgt, false),
            CilCode.Ble_Un => (CilCode.Cgt_Un, false),
            _ => null
        };
    }

    private static ConstEvalComparison? MapComparison(CilCode op)
    {
        return op switch
        {
            CilCode.Ceq => ConstEvalComparison.Equal,
            CilCode.Clt => ConstEvalComparison.LessThan,
            CilCode.Cgt => ConstEvalComparison.GreaterThan,
            CilCode.Clt_Un => ConstEvalComparison.LessThanUnsigned,
            CilCode.Cgt_Un => ConstEvalComparison.GreaterThanUnsigned,
            _ => null
        };
    }

    // A slot narrower than the stack keeps only its own bits like the store that defines it.
    private static ConstantFact NarrowToSlot(CilInstruction store, ConstantFact stored)
    {
        return stored.Kind == ConstantKind.Constant
               && CorLibScalars.Of(MetadataFacts.SlotType(store.Operand)) is { NarrowsOnStore: true } narrow
               && ConstEval.TryFoldTruncate(stored.Value, narrow.Bits, narrow.IsSigned, out var kept)
            ? ConstantFact.Const(kept, isInt32: true)
            : stored;
    }

    private sealed class EntryTransfer : ISsaTransfer<ConstantFact>
    {
        private readonly SsaContext _ssa;
        private readonly IList<CilLocalVariable> _locals;

        public EntryTransfer(SsaContext ssa, IList<CilLocalVariable> locals)
        {
            _ssa = ssa;
            _locals = locals;
        }

        public IReadOnlyCollection<SsaValue> Reads => [];

        public void Run(SsaFacts<ConstantFact> facts)
        {
            foreach (var value in _ssa.Definitions)
                if (value.IsEntry)
                    facts.Set(value, EntryFact(value, _locals));
        }
    }

    private sealed class BlockTransfer : ISsaTransfer<ConstantFact>
    {
        private readonly Block _block;
        private readonly SccpFlow _flow;

        public BlockTransfer(SccpFlow flow, Block block)
        {
            _flow = flow;
            _block = block;

            List<SsaValue> reads = [];
            foreach (var statement in block.Statements)
                if (statement is ExpressionStatement<CilInstruction> expression)
                    flow.CollectReads(expression.Expression, reads);

            Reads = reads;
        }

        public IReadOnlyCollection<SsaValue> Reads { get; }

        public void Run(SsaFacts<ConstantFact> facts)
        {
            foreach (var statement in _block.Statements)
            {
                if (statement is not ExpressionStatement<CilInstruction>
                    {
                        Expression: InstructionExpression<CilInstruction> expression
                    })
                    continue;

                var instruction = expression.Instruction;
                if (IsControlFlow(instruction.OpCode.Code)) continue;
                if (!_flow._definedBy.TryGetValue(instruction, out var defined)) continue;

                facts.Set(defined, expression.Arguments is [Expression<CilInstruction> stored]
                    ? NarrowToSlot(instruction, _flow.Evaluate(stored, facts))
                    : ConstantFact.Bottom);
            }
        }
    }
}
