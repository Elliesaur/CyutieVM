using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class SsaFacts<TFact>
{
    private readonly ISsaAnalysis<TFact> _analysis;
    private readonly List<SsaValue> _changedValues = [];
    private readonly Dictionary<SsaValue, TFact> _facts = [];

    internal SsaFacts(ISsaAnalysis<TFact> analysis, SsaExecutable? reach)
    {
        _analysis = analysis;
        Executable = reach;
    }

    public IReadOnlyDictionary<SsaValue, TFact> All => _facts;

    public SsaExecutable? Executable { get; }

    /// <summary>Gets the fact of <paramref name="value" />. It is the top fact if none has been computed.</summary>
    public TFact Of(SsaValue value)
    {
        return _facts.TryGetValue(value, out var held) ? held : _analysis.Top;
    }

    /// <summary>
    ///     Sets the fact of <paramref name="value" />. It must not move against the order of the analysis.
    /// </summary>
    public void Set(SsaValue value, TFact fact)
    {
        var held = Of(value);
        if (_analysis.Equal(held, fact))
        {
            _facts.TryAdd(value, fact);

            return;
        }

        if (!_analysis.Grows(held, fact))
            throw new InvalidOperationException(
                $"The fact of {value} moved from {held} to {fact} against the order of its analysis.");

        _facts[value] = fact;
        _changedValues.Add(value);
    }

    internal IReadOnlyList<SsaValue> TakeChanged()
    {
        var taken = _changedValues.ToArray();
        _changedValues.Clear();

        return taken;
    }
}
