using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes.Analyses;

internal interface ISsaTransfer<TFact>
{
    IReadOnlyCollection<SsaValue> Reads { get; }

    void Run(SsaFacts<TFact> facts);
}
