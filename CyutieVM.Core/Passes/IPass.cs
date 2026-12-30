using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes;

internal interface IPass
{
    string Name { get; }

    /// <summary>Runs this pass once and returns whether it changed anything.</summary>
    bool Run(EchoCfg cfg, SsaContext ssa);
}
