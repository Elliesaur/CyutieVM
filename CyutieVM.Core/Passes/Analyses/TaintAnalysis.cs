using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class TaintAnalysis : IAnalysis<TaintResult>
{
    private readonly bool _argumentsAreTainted;
    private readonly ITaintSourceSet _sources;

    public TaintAnalysis(ITaintSourceSet sources, bool argumentsAreTainted)
    {
        _sources = sources;
        _argumentsAreTainted = argumentsAreTainted;
    }

    public TaintResult Compute(EchoCfg cfg, SsaContext ssa)
    {
        var stores = new StoreDefinitionAnalysis().Compute(cfg, ssa);
        var flow = new TaintFlow(ssa, stores, _sources, _argumentsAreTainted);
        var facts = new SsaSolver<bool>(ssa, flow).Solve();

        var taintedValues = new HashSet<SsaValue>(
            facts.All.Where(pair => pair.Value).Select(pair => pair.Key));
        var taintedExpressions = new HashSet<InstructionExpression<CilInstruction>>();

        var candidates = new List<CilInstruction>();
        foreach (var block in cfg.Blocks)
        foreach (var statement in block.Statements)
            if (statement is ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> top
                })
            {
                CollectTainted(top, flow, facts, taintedExpressions);
                CollectCandidates(top, taintedExpressions, candidates);
            }

        return new TaintResult(taintedValues, candidates);
    }

    private static void CollectTainted(
        InstructionExpression<CilInstruction> expression,
        TaintFlow flow,
        SsaFacts<bool> facts,
        HashSet<InstructionExpression<CilInstruction>> taintedExpressions)
    {
        foreach (var argument in expression.Arguments)
            if (argument is InstructionExpression<CilInstruction> nested)
                CollectTainted(nested, flow, facts, taintedExpressions);

        if (flow.IsTainted(expression, facts))
            taintedExpressions.Add(expression);
    }

    private static void CollectCandidates(
        InstructionExpression<CilInstruction> expression,
        HashSet<InstructionExpression<CilInstruction>> taintedExpressions,
        List<CilInstruction> candidates)
    {
        foreach (var argument in expression.Arguments)
            if (argument is InstructionExpression<CilInstruction> nested)
                CollectCandidates(nested, taintedExpressions, candidates);

        var operands = expression.Arguments.OfType<InstructionExpression<CilInstruction>>().ToArray();

        // A zero-test branch compares against a literal folded into the opcode.
        if (IsZeroTest(expression.Instruction) && operands.Length == 1
                                               && taintedExpressions.Contains(operands[0]))
        {
            candidates.Add(expression.Instruction);
            return;
        }

        if (!IsComparison(expression.Instruction) && !IsComparingBranch(expression.Instruction)) return;
        if (operands.Length != 2) return;

        if (operands.Count(taintedExpressions.Contains) == 1
            && operands.Count(o => IsLiteral(o.Instruction)) == 1)
            candidates.Add(expression.Instruction);
    }

    private static bool IsComparingBranch(CilInstruction instruction)
    {
        return instruction.OpCode.Code
            is CilCode.Beq or CilCode.Beq_S or CilCode.Bne_Un or CilCode.Bne_Un_S
            or CilCode.Blt or CilCode.Blt_S or CilCode.Blt_Un or CilCode.Blt_Un_S
            or CilCode.Ble or CilCode.Ble_S or CilCode.Ble_Un or CilCode.Ble_Un_S
            or CilCode.Bgt or CilCode.Bgt_S or CilCode.Bgt_Un or CilCode.Bgt_Un_S
            or CilCode.Bge or CilCode.Bge_S or CilCode.Bge_Un or CilCode.Bge_Un_S;
    }

    private static bool IsZeroTest(CilInstruction instruction)
    {
        return instruction.OpCode.Code
            is CilCode.Brtrue or CilCode.Brtrue_S or CilCode.Brfalse or CilCode.Brfalse_S;
    }

    private static bool IsComparison(CilInstruction instruction)
    {
        return instruction.OpCode.Code
            is CilCode.Ceq or CilCode.Clt or CilCode.Clt_Un or CilCode.Cgt or CilCode.Cgt_Un;
    }

    private static bool IsLiteral(CilInstruction instruction)
    {
        return instruction.IsLdcI4() || instruction.OpCode.Code is CilCode.Ldc_I8;
    }
}
