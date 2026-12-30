using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes;

/// <summary>Threads branches whose outcome a dominating branch on the same value already determines.</summary>
internal sealed class JumpThreading : IPass
{
    public string Name => "JumpThreading";

    public bool Run(EchoCfg cfg, SsaContext ssa)
    {
        return new JumpThreadingRun(cfg, ssa).Run();
    }
}
