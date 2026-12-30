using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Compile.Residue;

/// <summary>Determines what each comparison a method makes depends on.</summary>
internal static class ResidueAnalysis
{
    public static ResidueCensus Of(LoweredMethod lowered, Extractor extractor)
    {
        Dictionary<Block, IReadOnlyDictionary<EClassId, ENode>> chosen = [];
        foreach (var block in lowered.Order)
        {
            var code = lowered.BlockCodes[block];
            chosen[block] = extractor.ExtractMulti(code.Graph, BlockRoots.ForExtraction(code));
        }

        var flow = new ResidueFlow(lowered, chosen);
        var facts = new SsaSolver<ResidueFact>(lowered.Ssa, flow).Solve();

        return flow.Census(facts);
    }
}
