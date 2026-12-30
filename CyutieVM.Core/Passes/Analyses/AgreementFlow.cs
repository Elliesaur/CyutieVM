using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class AgreementFlow<TValue> : ISsaAnalysis<AgreementFact<TValue>>
{
    private readonly List<ISsaTransfer<AgreementFact<TValue>>> _transfers = [];

    private AgreementFlow(SsaContext ssa, Func<SsaValue, AgreementFact<TValue>> sourceFact)
    {
        HashSet<SsaValue> phiResults = [..ssa.Phis.Select(phi => phi.Result)];
        HashSet<SsaValue> seen = [];

        foreach (var phi in ssa.Phis)
        foreach (var (_, incoming) in phi.Sources)
            if (!phiResults.Contains(incoming) && seen.Add(incoming))
                _transfers.Add(new SourceTransfer(incoming, sourceFact(incoming)));
    }

    public AgreementFact<TValue> Top => AgreementFact<TValue>.Unreached;

    public IReadOnlyList<ISsaTransfer<AgreementFact<TValue>>> Transfers => _transfers;

    public static SsaFacts<AgreementFact<TValue>> Resolve(SsaContext ssa,
        Func<SsaValue, AgreementFact<TValue>> sourceFact)
    {
        return new SsaSolver<AgreementFact<TValue>>(ssa, new AgreementFlow<TValue>(ssa, sourceFact)).Solve();
    }

    public AgreementFact<TValue> Meet(AgreementFact<TValue> left, AgreementFact<TValue> right)
    {
        return left.Meet(right);
    }

    public bool Equal(AgreementFact<TValue> left, AgreementFact<TValue> right)
    {
        return left.Equals(right);
    }

    public bool Grows(AgreementFact<TValue> held, AgreementFact<TValue> next)
    {
        return next.State > held.State;
    }

    private sealed class SourceTransfer : ISsaTransfer<AgreementFact<TValue>>
    {
        private readonly AgreementFact<TValue> _fact;
        private readonly SsaValue _value;

        public SourceTransfer(SsaValue value, AgreementFact<TValue> fact)
        {
            _value = value;
            _fact = fact;
        }

        public IReadOnlyCollection<SsaValue> Reads => [];

        public void Run(SsaFacts<AgreementFact<TValue>> facts)
        {
            facts.Set(_value, _fact);
        }
    }
}
