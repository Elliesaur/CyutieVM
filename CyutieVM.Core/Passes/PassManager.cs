using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes;

/// <summary>Runs a declared pipeline of transforms to a fixpoint.</summary>
internal sealed class PassManager
{
    private readonly PassPipeline _pipeline;

    public PassManager(PassPipeline pipeline)
    {
        _pipeline = pipeline;
    }

    public PassManagerResult Run(EchoCfg cfg, SsaContext ssa)
    {
        for (var round = 0; round < _pipeline.MaxRounds; round++)
        {
            var changed = false;
            foreach (var pass in _pipeline.Passes)
                changed |= pass.Run(cfg, ssa);

            if (!changed)
                return new PassManagerResult(round + 1, true);
        }

        return new PassManagerResult(_pipeline.MaxRounds, _pipeline.MaxRounds == 0);
    }
}
