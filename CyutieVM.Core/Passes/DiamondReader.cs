using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Values;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Passes;

internal sealed class DiamondReader
{
    private static readonly HashSet<CilCode> Computes =
    [
        CilCode.Add, CilCode.Sub, CilCode.Mul, CilCode.Neg, CilCode.Not, CilCode.And, CilCode.Or, CilCode.Xor,
        CilCode.Shl, CilCode.Shr, CilCode.Shr_Un, CilCode.Ceq, CilCode.Cgt, CilCode.Cgt_Un, CilCode.Clt,
        CilCode.Clt_Un, CilCode.Conv_I1, CilCode.Conv_I2, CilCode.Conv_I4, CilCode.Conv_I8, CilCode.Conv_I,
        CilCode.Conv_U1, CilCode.Conv_U2, CilCode.Conv_U4, CilCode.Conv_U8, CilCode.Conv_U, CilCode.Conv_R4,
        CilCode.Conv_R8, CilCode.Dup
    ];

    private static readonly HashSet<CilCode> Int32Results =
    [
        CilCode.Ceq, CilCode.Cgt, CilCode.Cgt_Un, CilCode.Clt, CilCode.Clt_Un, CilCode.Conv_I1, CilCode.Conv_I2,
        CilCode.Conv_I4, CilCode.Conv_U1, CilCode.Conv_U2, CilCode.Conv_U4
    ];

    private static readonly HashSet<CilCode> Int32Arithmetic =
    [
        CilCode.Add, CilCode.Sub, CilCode.Mul, CilCode.Neg, CilCode.Not, CilCode.And, CilCode.Or, CilCode.Xor,
        CilCode.Shl, CilCode.Shr, CilCode.Shr_Un, CilCode.Div, CilCode.Div_Un, CilCode.Rem, CilCode.Rem_Un
    ];

    private readonly EchoCfg _cfg;
    private readonly SsaContext _ssa;
    private readonly RegionMap _regions;
    private IReadOnlySet<SsaVariable>? _handlerLocals;

    public DiamondReader(EchoCfg cfg, SsaContext ssa)
    {
        _cfg = cfg;
        _ssa = ssa;
        _regions = new RegionMap(cfg);
    }

    public DiamondOutcome? Read(Block head, out ConvertibleDiamond? diamond)
    {
        diamond = null;
        if (!TryReadBranch(head, out var branch, out var label)) return null;

        var successors = head.Successors;
        if (successors.Count != 2) return DiamondOutcome.ArmNotSingleBlock;
        var taken = successors.FirstOrDefault(block => block.Offset == label.Offset);
        var fallThrough = successors.FirstOrDefault(block => !ReferenceEquals(block, taken));
        if (taken is null || fallThrough is null) return DiamondOutcome.ArmNotSingleBlock;

        var chain = new ConditionChain(
            [head], branch, Condition.Of(branch, true, false, false), taken, fallThrough,
            new HashSet<IVariable>(ReferenceEqualityComparer.Instance), []);
        var declined = DiamondOutcome.ArmNotSingleBlock;
        IReadOnlyList<Block> arms;
        Block join;
        while (!TryReadShape(chain.Heads, chain.JumpTarget, chain.FallThrough, out arms, out join))
        {
            if (!TryJoin(chain, ref declined, out var longer))
                return declined == DiamondOutcome.ArmNotSingleBlock && Returns(chain.JumpTarget) && Returns(chain.FallThrough)
                    ? DiamondOutcome.ArmsReturn
                    : declined;

            chain = longer;
        }

        return ReadShape(chain, arms, join, out diamond);
    }

    private DiamondOutcome ReadShape(
        ConditionChain chain, IReadOnlyList<Block> arms, Block join, out ConvertibleDiamond? diamond)
    {
        diamond = null;
        if (_cfg.ExceptionHandlers.Count > 0
            && (!_regions.Together([.. chain.Heads, .. arms, join]) || arms.Any(_regions.IsEntry)))
            return DiamondOutcome.RegionBoundary;

        var entries = join.Predecessors;
        var headEntries = entries.Where(entry => chain.Heads.Contains(entry)).ToList();
        if (entries.Any(entry => !chain.Heads.Contains(entry) && !arms.Contains(entry))
            || arms.Any(arm => !entries.Contains(arm))
            || (arms.Count == 2 ? headEntries.Count != 0 : headEntries.Count == 0)
            || ReferenceEquals(join, _cfg.Dominators.Root))
            return DiamondOutcome.JoinHasOtherEntries;
        if (arms.Any(arm => _ssa.PhisAt(arm).Any(phi => !_ssa.IsDead(phi.Result))))
            return DiamondOutcome.ArmNotSingleBlock;
        if (join.Phis.Count > 0) return DiamondOutcome.StackMerge;

        var takenEntry = ReferenceEquals(chain.JumpTarget, join) ? headEntries[0] : chain.JumpTarget;
        var fallEntry = ReferenceEquals(chain.FallThrough, join) ? headEntries[0] : chain.FallThrough;
        HashSet<IVariable> bound = new(chain.Bound, ReferenceEqualityComparer.Instance);
        List<IReadOnlyList<Statement<CilInstruction>>> body = [];
        foreach (var arm in arms)
            if (ReadArm(arm, bound, body) is { } armOutcome)
                return armOutcome;

        if (IsReadElsewhere(bound, [.. arms, .. chain.Heads])) return DiamondOutcome.ReadPastJoin;
        List<SsaPhi> merges = [];
        List<SsaPhi> unread = [];
        foreach (var phi in _ssa.PhisAt(join))
        {
            if (_ssa.IsDead(phi.Result))
            {
                unread.Add(phi);
                continue;
            }

            if (!phi.NamesPredecessor(takenEntry) || !phi.NamesPredecessor(fallEntry)
                                                  || !headEntries.All(phi.NamesPredecessor)
                                                  || headEntries.Select(phi.IncomingFrom)
                                                      .Distinct(ReferenceEqualityComparer.Instance).Count() > 1
                                                  || !(IsDefinedIn(phi.IncomingFrom(takenEntry), arms)
                                                       || IsDefinedIn(phi.IncomingFrom(fallEntry), arms)))
                return DiamondOutcome.ArmLeavesOldValue;

            merges.Add(phi);
        }

        if (merges.Count == 0) return DiamondOutcome.NoMerge;

        diamond = new ConvertibleDiamond(chain, join, headEntries, arms, body, merges, unread);
        return DiamondOutcome.Converted;
    }

    private bool TryJoin(ConditionChain chain, ref DiamondOutcome declined, out ConditionChain longer)
    {
        longer = chain;
        if (chain.Heads.Count > _cfg.Blocks.Count) return false;

        foreach (var inner in new[] { chain.JumpTarget, chain.FallThrough })
        {
            var shared = ReferenceEquals(inner, chain.JumpTarget) ? chain.FallThrough : chain.JumpTarget;
            if (chain.Heads.Contains(inner) || !EnteredOnlyFrom(inner, chain.Heads)
                                            || !TryReadBranch(inner, out var branch, out var label))
                continue;

            var successors = inner.Successors;
            if (successors.Count != 2) continue;

            var innerTaken = successors.FirstOrDefault(block => block.Offset == label.Offset);
            if (innerTaken is null) continue;

            var innerFall = successors.First(block => !ReferenceEquals(block, innerTaken));
            var jumps = ReferenceEquals(innerFall, shared);
            var onward = jumps ? innerTaken : innerFall;
            if ((!jumps && !ReferenceEquals(innerTaken, shared)) || chain.Heads.Contains(onward)) continue;

            if (_ssa.PhisAt(inner).Any(phi => !_ssa.IsDead(phi.Result)))
            {
                declined = DiamondOutcome.ConditionHasEffect;
                continue;
            }

            HashSet<IVariable> bound = new(chain.Bound, ReferenceEqualityComparer.Instance);
            List<IReadOnlyList<Statement<CilInstruction>>> body = [.. chain.Body];
            if (!ReadInnerHead(inner, branch, bound, body))
            {
                declined = DiamondOutcome.ConditionHasEffect;
                continue;
            }

            if (!IsExpressible(branch, BindingsOf(inner))
                || !IsExpressible(chain.Branch, BindingsOf(chain.Heads[0])))
            {
                declined = DiamondOutcome.UnprovenCondition;
                continue;
            }

            var first = chain.IsSingle ? LeafOf(chain.Branch, true, BindingsOf(chain.Heads[0])) : chain.Condition;
            var reached = ReferenceEquals(inner, chain.JumpTarget) ? first : first.Negate();
            longer = new ConditionChain(
                [.. chain.Heads, inner], chain.Branch,
                Condition.And(reached, LeafOf(branch, jumps, BindingsOf(inner))), onward, shared, bound, body);
            return true;
        }

        return false;
    }

    private static bool Returns(Block block)
    {
        return block.Statements is [.., ExpressionStatement<CilInstruction>
        {
            Expression: InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ret }
        }];
    }

    private static Condition LeafOf(
        InstructionExpression<CilInstruction> branch, bool jumps,
        Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        return Condition.Of(
            branch, jumps, branch.Arguments.Count == 1 && IsBoolean(branch.Arguments[0], bindings),
            IsFloatCompare(branch, bindings));
    }

    private static bool EnteredOnlyFrom(Block block, IReadOnlyList<Block> heads)
    {
        var entries = block.Predecessors;
        return entries.Count > 0 && entries.All(entry => heads.Contains(entry));
    }

    public static bool IsDefinedIn(SsaValue value, IReadOnlyList<Block> arms)
    {
        return arms.Any(arm => ReferenceEquals(arm, value.DefBlock));
    }

    private static bool TryReadShape(
        IReadOnlyList<Block> heads, Block taken, Block fallThrough, out IReadOnlyList<Block> arms, out Block join)
    {
        arms = [];
        join = heads[0];
        var afterTaken = EnteredOnlyFrom(taken, heads) && !heads.Contains(taken) && taken.Successors is [var onward]
            ? onward
            : null;
        var afterFall = EnteredOnlyFrom(fallThrough, heads) && !heads.Contains(fallThrough)
                                                           && fallThrough.Successors is [var next]
            ? next
            : null;

        if (afterTaken is not null && ReferenceEquals(afterTaken, afterFall))
        {
            arms = [fallThrough, taken];
            join = afterTaken;
        }
        else if (afterTaken is not null && ReferenceEquals(afterTaken, fallThrough))
        {
            arms = [taken];
            join = fallThrough;
        }
        else if (afterFall is not null && ReferenceEquals(afterFall, taken))
        {
            arms = [fallThrough];
            join = taken;
        }
        else
        {
            return false;
        }

        return !heads.Contains(join);
    }

    private static bool TryReadBranch(
        Block head, out InstructionExpression<CilInstruction> branch, out ICilLabel label)
    {
        branch = null!;
        label = null!;
        if (head.Statements is not [.., ExpressionStatement<CilInstruction>
            {
                Expression: InstructionExpression<CilInstruction> found
            }]
            || found.Instruction.Operand is not ICilLabel target)
            return false;

        var code = found.Instruction.OpCode.Code;
        var arity = code is CilCode.Brtrue or CilCode.Brfalse
            ? 1
            : BlockLowerer.CompareBranchSelector(code) is null
                ? 0
                : 2;
        if (arity == 0 || found.Arguments.Count != arity) return false;

        branch = found;
        label = target;
        return true;
    }

    private bool ReadInnerHead(
        Block inner, InstructionExpression<CilInstruction> innerBranch, HashSet<IVariable> bound,
        List<IReadOnlyList<Statement<CilInstruction>>> body)
    {
        var branch = inner.Statements[^1];
        foreach (var segment in inner.Segments)
        {
            List<Statement<CilInstruction>> kept = [];
            foreach (var statement in segment)
            {
                if (ReferenceEquals(statement, branch)) continue;
                if (statement is not AssignmentStatement<CilInstruction> assignment
                    || ReadPure(assignment.Expression, bound) is not null)
                    return false;

                foreach (var variable in assignment.Variables)
                    bound.Add(variable);

                kept.Add(statement);
            }

            if (kept.Count > 0) body.Add(kept);
        }

        return innerBranch.Arguments.All(operand => ReadPure(operand, bound) is null);
    }

    private static bool IsExpressible(
        InstructionExpression<CilInstruction> branch, Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        return branch.Arguments.Count switch
        {
            2 => IsFloatCompare(branch, bindings) || branch.Arguments.All(operand => IsNotFloat(operand, bindings)),
            1 => IsBoolean(branch.Arguments[0], bindings) || IsInt32(branch.Arguments[0], bindings),
            _ => false
        };
    }

    private static bool IsInt32(
        Expression<CilInstruction> expression, Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        switch (expression)
        {
            case VariableExpression<CilInstruction> read:
                return bindings.TryGetValue(read.Variable, out var bound) && IsInt32(bound, bindings);

            case InstructionExpression<CilInstruction> { Arguments.Count: 0 } leaf:
                var instruction = leaf.Instruction;
                return instruction.IsLdcI4()
                       || (instruction.IsLdloc() && instruction.Operand is CilLocalVariable local
                                                 && WidthInference.WidthOf(local.VariableType) == Width.Int32)
                       || (instruction.IsLdarg() && instruction.Operand is Parameter parameter
                                                 && WidthInference.WidthOf(parameter.ParameterType) == Width.Int32);

            case InstructionExpression<CilInstruction> computed:
                var code = computed.Instruction.OpCode.Code;
                return Int32Results.Contains(code)
                       || (Int32Arithmetic.Contains(code) && computed.Arguments.All(argument => IsInt32(argument, bindings)));

            default:
                return false;
        }
    }

    private static bool IsBoolean(
        Expression<CilInstruction> expression, Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        return expression switch
        {
            VariableExpression<CilInstruction> read =>
                bindings.TryGetValue(read.Variable, out var bound) && IsBoolean(bound, bindings),
            InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ceq or CilCode.Cgt
                or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un } => true,
            _ => false
        };
    }

    private DiamondOutcome? ReadArm(
        Block arm, HashSet<IVariable> bound, List<IReadOnlyList<Statement<CilInstruction>>> body)
    {
        for (var at = 0; at < arm.Segments.Count; at++)
        {
            var segment = arm.Segments[at];
            var count = segment.Count;
            if (at == arm.Segments.Count - 1 && count > 0 && segment[count - 1] is ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Br }
                })
                count--;

            List<Statement<CilInstruction>> kept = [];
            for (var i = 0; i < count; i++)
            {
                var statement = segment[i];
                switch (statement)
                {
                    case AssignmentStatement<CilInstruction> assignment:
                        if (ReadPure(assignment.Expression, bound) is { } impure) return impure;

                        foreach (var variable in assignment.Variables)
                            bound.Add(variable);
                        break;

                    case ExpressionStatement<CilInstruction>
                    {
                        Expression: InstructionExpression<CilInstruction> { Arguments.Count: > 0 } store
                    } when store.Instruction.IsStloc() || store.Instruction.IsStarg():
                        if (ReadStore(store, bound) is { } refused) return refused;
                        break;

                    default:
                        return DiamondOutcome.ArmHasEffect;
                }

                kept.Add(statement);
            }

            if (kept.Count > 0) body.Add(kept);
        }

        return null;
    }

    private DiamondOutcome? ReadStore(InstructionExpression<CilInstruction> store, HashSet<IVariable> bound)
    {
        var instruction = store.Instruction;
        if (instruction.Operand is not { } slot) return DiamondOutcome.ArmHasEffect;
        if (IsStruct(slot)) return DiamondOutcome.StructValue;

        if (_ssa.AddressTakenSlots.Contains(slot) || !_ssa.DefinedBy.ContainsKey(instruction))
            return DiamondOutcome.ArmHasEffect;
        if (SharedWithHandler(slot)) return DiamondOutcome.HandlerLocal;

        foreach (var argument in store.Arguments)
            if (ReadPure(argument, bound) is { } refused)
                return refused;

        return null;
    }

    private bool IsReadElsewhere(HashSet<IVariable> bound, IReadOnlyList<Block> excluded)
    {
        if (bound.Count == 0) return false;

        foreach (var block in _cfg.Blocks)
        {
            if (excluded.Any(other => ReferenceEquals(other, block))) continue;

            foreach (var statement in block.Statements)
            foreach (var node in statement.GetAllNodes())
                if (node is VariableExpression<CilInstruction> read && bound.Contains(read.Variable))
                    return true;
        }

        return false;
    }

    private DiamondOutcome? ReadPure(Expression<CilInstruction> expression, HashSet<IVariable> bound)
    {
        switch (expression)
        {
            case VariableExpression<CilInstruction> read:
                return bound.Contains(read.Variable) ? null : DiamondOutcome.ArmHasEffect;

            case InstructionExpression<CilInstruction> { Arguments.Count: 0 } leaf:
                return ReadLeaf(leaf.Instruction);

            case InstructionExpression<CilInstruction> computed:
                if (!Computes.Contains(computed.Instruction.OpCode.Code) && !IsSafeDivision(computed))
                    return DiamondOutcome.ArmHasEffect;

                foreach (var argument in computed.Arguments)
                    if (ReadPure(argument, bound) is { } refused)
                        return refused;

                return null;

            default:
                return DiamondOutcome.ArmHasEffect;
        }
    }

    private DiamondOutcome? ReadLeaf(CilInstruction instruction)
    {
        if (instruction.IsLdcI4() || instruction.OpCode.Code is CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8
                or CilCode.Ldnull or CilCode.Ldstr)
            return null;

        if (!instruction.IsLdloc() && !instruction.IsLdarg()) return DiamondOutcome.ArmHasEffect;
        if (instruction.Operand is not { } slot) return DiamondOutcome.ArmHasEffect;
        if (IsStruct(slot)) return DiamondOutcome.StructValue;

        return _ssa.AddressTakenSlots.Contains(slot) ? DiamondOutcome.ArmHasEffect : null;
    }

    private static Dictionary<IVariable, Expression<CilInstruction>> BindingsOf(Block block)
    {
        Dictionary<IVariable, Expression<CilInstruction>> bindings = new(ReferenceEqualityComparer.Instance);
        foreach (var statement in block.Statements)
            if (statement is AssignmentStatement<CilInstruction> assignment)
                foreach (var variable in assignment.Variables)
                    bindings[variable] = assignment.Expression;

        return bindings;
    }

    private static bool IsFloatCompare(
        InstructionExpression<CilInstruction> branch, Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        return branch.Arguments.Count == 2 && branch.Arguments.Any(operand => IsFloat(operand, bindings));
    }

    private static bool IsFloat(
        Expression<CilInstruction> expression, Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        switch (expression)
        {
            case VariableExpression<CilInstruction> read:
                return bindings.TryGetValue(read.Variable, out var bound) && IsFloat(bound, bindings);

            case InstructionExpression<CilInstruction> { Arguments.Count: 0 } leaf:
                var instruction = leaf.Instruction;
                return instruction.OpCode.Code is CilCode.Ldc_R4 or CilCode.Ldc_R8
                       || (instruction.IsLdloc() && instruction.Operand is CilLocalVariable local
                                                 && WidthInference.WidthOf(local.VariableType).IsFloatingPoint())
                       || (instruction.IsLdarg() && instruction.Operand is Parameter parameter
                                                 && WidthInference.WidthOf(parameter.ParameterType)
                                                     .IsFloatingPoint());

            case InstructionExpression<CilInstruction> computed:
                return computed.Instruction.OpCode.Code is CilCode.Conv_R4 or CilCode.Conv_R8
                       || (computed.Instruction.OpCode.Code is CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.Neg
                           && computed.Arguments.Any(argument => IsFloat(argument, bindings)));

            default:
                return false;
        }
    }

    private static bool IsNotFloat(
        Expression<CilInstruction> expression, Dictionary<IVariable, Expression<CilInstruction>> bindings)
    {
        return expression switch
        {
            VariableExpression<CilInstruction> read =>
                bindings.TryGetValue(read.Variable, out var bound) && IsNotFloat(bound, bindings),
            InstructionExpression<CilInstruction> { Arguments.Count: 0 } leaf =>
                WidthInference.ProvablyNotFloat(leaf.Instruction),
            InstructionExpression<CilInstruction> computed =>
                (Computes.Contains(computed.Instruction.OpCode.Code) || IsSafeDivision(computed)
                 || WidthInference.ProvablyNotFloat(computed.Instruction))
                && computed.Arguments.All(argument => IsNotFloat(argument, bindings)),
            _ => false
        };
    }

    private static bool IsSafeDivision(InstructionExpression<CilInstruction> expression)
    {
        return expression.Instruction.OpCode.Code is CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un
               && expression.Arguments is [_, InstructionExpression<CilInstruction> { Arguments.Count: 0 } divisor]
               && divisor.Instruction.IsLdcI4()
               && divisor.Instruction.GetLdcI4Constant() is not (0 or -1);
    }

    private static bool IsStruct(object slot)
    {
        return slot switch
        {
            CilLocalVariable local => StructFieldAccess.StructTypeOf(local.VariableType) is not null,
            Parameter parameter => StructFieldAccess.StructTypeOf(parameter.ParameterType) is not null,
            _ => true
        };
    }

    private bool SharedWithHandler(object slot)
    {
        if (_cfg.ExceptionHandlers.Count == 0) return false;

        _handlerLocals ??= SharedLocals();
        return slot switch
        {
            CilLocalVariable local => _handlerLocals.Contains(new SsaVariable(false, local.Index)),
            Parameter parameter => _handlerLocals.Contains(new SsaVariable(true, parameter.Index)),
            _ => true
        };
    }

    private IReadOnlySet<SsaVariable> SharedLocals()
    {
        HashSet<SsaVariable> shared = [.. CfgCodeGenerator.HandlerMemoryLocals(_cfg, _ssa, true)];
        foreach (var phi in _ssa.Phis)
            if (phi.Sources.Count == 0 && !_ssa.IsDead(phi.Result) && _ssa.IsRead(phi.Result))
                shared.Add(phi.Variable);

        return shared;
    }
}
