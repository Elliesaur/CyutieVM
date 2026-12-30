using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class TaintFlow : ISsaAnalysis<bool>
{
    private readonly SsaContext _ssa;
    private readonly ITaintSourceSet _sources;

    public TaintFlow(
        SsaContext ssa, StoreDefinitions stores, ITaintSourceSet sources, bool argumentsAreTainted)
    {
        _ssa = ssa;
        _sources = sources;

        List<ISsaTransfer<bool>> transfers = [];
        if (argumentsAreTainted)
            transfers.Add(new ParameterTransfer(ssa));

        foreach (var (value, expression) in stores.DefiningExpression)
            transfers.Add(new StoreTransfer(this, value, expression));

        Transfers = transfers;
    }

    public bool Top => false;

    public IReadOnlyList<ISsaTransfer<bool>> Transfers { get; }

    public bool Meet(bool left, bool right)
    {
        return left || right;
    }

    public bool Equal(bool left, bool right)
    {
        return left == right;
    }

    public bool Grows(bool held, bool next)
    {
        return !held || next;
    }

    public bool IsTainted(InstructionExpression<CilInstruction> expression, SsaFacts<bool> facts)
    {
        foreach (var argument in expression.Arguments)
            if (argument is InstructionExpression<CilInstruction> nested && IsTainted(nested, facts))
                return true;

        var instruction = expression.Instruction;

        if (_sources.TryClassify(instruction, out _))
            return true;

        return IsSlotLoad(instruction)
               && _ssa.ReachingDefinition(instruction) is { } reaching
               && facts.Of(reaching);
    }

    private void CollectReads(InstructionExpression<CilInstruction> expression, List<SsaValue> reads)
    {
        foreach (var argument in expression.Arguments)
            if (argument is InstructionExpression<CilInstruction> nested)
                CollectReads(nested, reads);

        if (IsSlotLoad(expression.Instruction) && _ssa.ReachingDefinition(expression.Instruction) is { } reaching)
            reads.Add(reaching);
    }

    private static bool IsSlotLoad(CilInstruction instruction)
    {
        return instruction.IsLdloc() || instruction.IsLdarg();
    }

    private sealed class ParameterTransfer : ISsaTransfer<bool>
    {
        private readonly SsaContext _ssa;

        public ParameterTransfer(SsaContext ssa)
        {
            _ssa = ssa;
        }

        public IReadOnlyCollection<SsaValue> Reads => [];

        public void Run(SsaFacts<bool> facts)
        {
            foreach (var value in _ssa.Definitions)
                if (value.Kind == SsaDefKind.Entry && value.Variable.IsParameter)
                    facts.Set(value, true);
        }
    }

    private sealed class StoreTransfer : ISsaTransfer<bool>
    {
        private readonly InstructionExpression<CilInstruction> _expression;
        private readonly TaintFlow _flow;
        private readonly SsaValue _value;

        public StoreTransfer(TaintFlow flow, SsaValue value, InstructionExpression<CilInstruction> expression)
        {
            _flow = flow;
            _value = value;
            _expression = expression;

            List<SsaValue> reads = [];
            flow.CollectReads(expression, reads);
            Reads = reads;
        }

        public IReadOnlyCollection<SsaValue> Reads { get; }

        public void Run(SsaFacts<bool> facts)
        {
            if (_flow.IsTainted(_expression, facts))
                facts.Set(_value, true);
        }
    }
}
