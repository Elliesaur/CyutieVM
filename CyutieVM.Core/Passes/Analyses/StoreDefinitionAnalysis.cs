using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class StoreDefinitionAnalysis : IAnalysis<StoreDefinitions>
{
    public StoreDefinitions Compute(EchoCfg cfg, SsaContext ssa)
    {
        var assignByBlockVar = new Dictionary<(Block, SsaVariable), Queue<SsaValue>>();
        foreach (var value in ssa.Definitions)
        {
            if (value.Kind != SsaDefKind.Assignment) continue;
            var key = (value.DefBlock, value.Variable);
            (assignByBlockVar.TryGetValue(key, out var queue)
                ? queue
                : assignByBlockVar[key] = new Queue<SsaValue>()).Enqueue(value);
        }

        var definedBy = new Dictionary<CilInstruction, SsaValue>();
        var blockOf = new Dictionary<CilInstruction, Block>();
        var definingExpression = new Dictionary<SsaValue, InstructionExpression<CilInstruction>>();
        var unmodelled = new HashSet<CilInstruction>();

        foreach (var block in cfg.Blocks)
        foreach (var statement in block.Statements)
            if (statement is ExpressionStatement<CilInstruction>
                {
                    Expression: InstructionExpression<CilInstruction> top
                })
                Walk(block, top, cfg.InstructionFacts, assignByBlockVar, definedBy, blockOf, definingExpression,
                    unmodelled);

        return new StoreDefinitions(definedBy, blockOf, definingExpression, unmodelled);
    }

    private static void Walk(
        Block block,
        InstructionExpression<CilInstruction> expression,
        IInstructionFacts facts,
        Dictionary<(Block, SsaVariable), Queue<SsaValue>> assignByBlockVar,
        Dictionary<CilInstruction, SsaValue> definedBy,
        Dictionary<CilInstruction, Block> blockOf,
        Dictionary<SsaValue, InstructionExpression<CilInstruction>> definingExpression,
        HashSet<CilInstruction> unmodelled)
    {
        foreach (var argument in expression.Arguments)
            if (argument is InstructionExpression<CilInstruction> nested)
                Walk(block, nested, facts, assignByBlockVar, definedBy, blockOf, definingExpression, unmodelled);

        var instruction = expression.Instruction;
        blockOf[instruction] = block;

        if (!facts.TryGetWrittenSlot(instruction, out var slot))
        {
            if (facts.WritesAnyVariable(instruction))
                unmodelled.Add(instruction);
            return;
        }

        if (!assignByBlockVar.TryGetValue((block, slot), out var queue) || queue.Count == 0)
            return;

        var value = queue.Dequeue();
        definedBy[instruction] = value;
        definingExpression[value] = expression;
    }
}
