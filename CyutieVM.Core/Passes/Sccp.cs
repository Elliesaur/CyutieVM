using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;

namespace CyutieVM.Core.Passes;

/// <summary>Propagates constants over SSA form along executable edges only.</summary>
internal sealed class Sccp : IPass
{
    public string Name => "Sccp";

    public bool Run(EchoCfg cfg, SsaContext ssa)
    {
        var stores = new StoreDefinitionAnalysis().Compute(cfg, ssa);

        // Folding through an unmodelled store gives a wrong result.
        if (stores.UnmodelledStores.Count > 0)
            throw new UnsupportedIlException(null,
                "An instruction writes a variable that is not a CIL local or parameter slot and its store cannot be "
                + "modelled.");

        var facts = new SsaSolver<ConstantFact>(ssa, new SccpFlow(cfg, ssa, stores)).Solve();

        return Apply(cfg, ssa, facts);
    }

    private static bool Apply(EchoCfg cfg, SsaContext ssa, SsaFacts<ConstantFact> facts)
    {
        var reach = facts.Executable ?? throw new InvalidOperationException("The constant analysis found no edges.");
        var changed = false;

        foreach (var (value, fact) in facts.All)
        {
            if (value.IsEntry || fact.Kind != ConstantKind.Constant) continue;

            // Reporting a known constant as a change would stop the pass from reaching a fixed point.
            var isNew = !ssa.TryGetConstant(value, out var existing) || !existing.Equals(fact.Value);
            ssa.SetConstant(value, fact.Value);
            if (isNew) changed = true;
        }

        // RemoveEdge also prunes unreachable blocks. Collect the dead edges before removing any.
        var deadEdges = new List<(Block From, Block To)>();
        foreach (var block in cfg.Blocks)
        {
            if (!reach.IsExecutable(block)) continue;

            foreach (var successor in block.Successors)
                if (!reach.IsExecutable(block, successor))
                    deadEdges.Add((block, successor));
        }

        foreach (var (from, to) in deadEdges)
            if (cfg.RemoveEdge(from, to))
                changed = true;

        return changed;
    }
}
