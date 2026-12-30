using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Passes.Analyses;

/// <summary>An <see cref="ISsaAnalysis{TFact}" /> whose transfers run only in reachable blocks.</summary>
internal interface ISsaEdgeAnalysis<TFact> : ISsaAnalysis<TFact>
{
    IReadOnlyList<Block> Entries { get; }

    Block BlockOf(ISsaTransfer<TFact> transfer);

    IReadOnlyList<Block> Successors(Block block, SsaFacts<TFact> facts);
}
