using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes.Analyses;

internal interface ISsaAnalysis<TFact>
{
    /// <summary>Gets the fact every value starts with. A phi also uses it for a source that has none yet.</summary>
    TFact Top { get; }

    IReadOnlyList<ISsaTransfer<TFact>> Transfers { get; }

    TFact Meet(TFact left, TFact right);

    bool Equal(TFact left, TFact right);

    /// <summary>
    ///     Determines whether <paramref name="next" /> is a fact that may follow <paramref name="held" />.
    /// </summary>
    bool Grows(TFact held, TFact next);

    bool CountsSource(SsaPhi phi, Block pred)
    {
        return true;
    }

    TFact AtPhi(SsaPhi phi, TFact met)
    {
        return met;
    }
}
