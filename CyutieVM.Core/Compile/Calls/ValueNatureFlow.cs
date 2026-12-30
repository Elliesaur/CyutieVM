using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select.Lowering;
using Echo.Ast;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Determines the nature of each SSA value from its defining statement.</summary>
internal sealed class ValueNatureFlow : ISsaAnalysis<ValueNature>
{
    private readonly SsaContext _ssa;
    private readonly ConcreteTypeRule _types;
    private readonly CopiedArrayTypes _copiedArrays;

    private ValueNatureFlow(
        SsaContext ssa,
        StoreDefinitions stores,
        ConcreteTypeRule types,
        MethodDefinition method,
        IReadOnlySet<MethodDefinition> hostEntered,
        CopiedArrayTypes copiedArrays)
    {
        _ssa = ssa;
        _types = types;
        _copiedArrays = copiedArrays;

        List<ISsaTransfer<ValueNature>> transfers = [];
        foreach (var value in ssa.Definitions)
        {
            if (value.IsPhi) continue;

            var hostOnly = ReferenceKindRule.HoldsOnlyHostObjects(method, value.Variable);
            transfers.Add(stores.DefiningExpression.TryGetValue(value, out var expression)
                ? new StoreTransfer(this, value, expression, hostOnly)
                : new FixedTransfer(value, Slotted(EntryNature(method, value, hostEntered), hostOnly)));
        }

        Transfers = transfers;
    }

    public ValueNature Top => ValueNature.Unreached;

    public IReadOnlyList<ISsaTransfer<ValueNature>> Transfers { get; }

    public static SsaFacts<ValueNature> Resolve(
        EchoCfg cfg,
        SsaContext ssa,
        ConcreteTypeRule types,
        MethodDefinition method,
        IReadOnlySet<MethodDefinition> hostEntered,
        CopiedArrayTypes copiedArrays)
    {
        var stores = new StoreDefinitionAnalysis().Compute(cfg, ssa);

        var flow = new ValueNatureFlow(ssa, stores, types, method, hostEntered, copiedArrays);

        return new SsaSolver<ValueNature>(ssa, flow).Solve();
    }

    public ValueNature Meet(ValueNature left, ValueNature right)
    {
        return left.Meet(right);
    }

    public bool Equal(ValueNature left, ValueNature right)
    {
        return left.Equals(right);
    }

    public bool Grows(ValueNature held, ValueNature next)
    {
        return next.Type.State >= held.Type.State && next.Kind.State >= held.Kind.State
               && (!next.OnlyNull || held.OnlyNull) && (next.MayBeNull || !held.MayBeNull);
    }

    private static ValueNature Slotted(ValueNature nature, bool hostOnly)
    {
        return hostOnly && nature.Type.State != AgreementState.Unreached ? nature.HeldByHost() : nature;
    }

    private static ValueNature EntryNature(
        MethodDefinition method, SsaValue value, IReadOnlySet<MethodDefinition> hostEntered)
    {
        return value is { IsEntry: true, Variable.IsParameter: true }
            ? ValueNature.Of(null, ReferenceKindRule.OfParameter(method, value.Variable.Index, hostEntered))
            : ValueNature.Nothing;
    }

    private ValueNature Of(Expression<CilInstruction> expression, SsaFacts<ValueNature> facts)
    {
        if (expression is not InstructionExpression<CilInstruction> produced) return ValueNature.Nothing;

        var instruction = produced.Instruction;
        if (instruction.OpCode.Code == CilCode.Ldnull) return ValueNature.Null;
        if (instruction.OpCode.Code == CilCode.Dup && produced.Arguments.Count == 1)
            return Of(produced.Arguments[0], facts);

        var held = ValueNature.Nothing;
        var copy = false;
        int? receiver = null;

        if (IsSlotLoad(instruction))
        {
            if (_ssa.ReachingDefinition(instruction) is { } reaching)
            {
                held = facts.Of(reaching);
                copy = true;
                if (held.Type.State == AgreementState.Unreached) return ValueNature.Unreached;
            }
        }
        else if (instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt && produced.Arguments.Count > 0)
        {
            var first = Of(produced.Arguments[0], facts);
            if (first.Type.State == AgreementState.Unreached) return ValueNature.Unreached;

            receiver = KnownValue(first.Type);
        }

        var typeId = _types.ConcreteType(instruction, receiver, KnownValue(held.Type));
        var kind = held.Kind.State == AgreementState.Known ? held.Kind.Value : ReferenceKind.Unknown;

        var nature = ValueNature.Of(typeId, ReferenceKindRule.Produced(instruction, typeId, kind, _copiedArrays),
            instruction.OpCode.Code != CilCode.Newobj);

        return copy ? nature.WithNullness(held.OnlyNull, held.MayBeNull) : nature;
    }

    private static int? KnownValue(AgreementFact<int> fact)
    {
        return fact.State == AgreementState.Known ? fact.Value : null;
    }

    private static bool IsSlotLoad(CilInstruction instruction)
    {
        return instruction.IsLdloc() || instruction.IsLdarg();
    }

    private void CollectReads(Expression<CilInstruction> expression, List<SsaValue> reads)
    {
        if (expression is not InstructionExpression<CilInstruction> produced) return;

        foreach (var argument in produced.Arguments) CollectReads(argument, reads);

        if (IsSlotLoad(produced.Instruction) && _ssa.ReachingDefinition(produced.Instruction) is { } reaching)
            reads.Add(reaching);
    }

    private sealed class FixedTransfer : ISsaTransfer<ValueNature>
    {
        private readonly ValueNature _nature;
        private readonly SsaValue _value;

        public FixedTransfer(SsaValue value, ValueNature nature)
        {
            _value = value;
            _nature = nature;
        }

        public IReadOnlyCollection<SsaValue> Reads => [];

        public void Run(SsaFacts<ValueNature> facts)
        {
            facts.Set(_value, _nature);
        }
    }

    private sealed class StoreTransfer : ISsaTransfer<ValueNature>
    {
        private readonly ValueNatureFlow _flow;
        private readonly Expression<CilInstruction>? _stored;
        private readonly SsaValue _value;
        private readonly bool _hostOnly;

        public StoreTransfer(
            ValueNatureFlow flow, SsaValue value, InstructionExpression<CilInstruction> store, bool hostOnly)
        {
            _flow = flow;
            _value = value;
            _hostOnly = hostOnly;
            _stored = store.Arguments.Count == 1 ? store.Arguments[0] : null;

            List<SsaValue> reads = [];
            if (_stored is not null) flow.CollectReads(_stored, reads);
            Reads = reads;
        }

        public IReadOnlyCollection<SsaValue> Reads { get; }

        public void Run(SsaFacts<ValueNature> facts)
        {
            var nature = _stored is null ? ValueNature.Nothing : _flow.Of(_stored, facts);
            if (nature.Type.State == AgreementState.Unreached) return;

            facts.Set(_value, facts.Of(_value).Meet(Slotted(nature, _hostOnly)));
        }
    }
}
