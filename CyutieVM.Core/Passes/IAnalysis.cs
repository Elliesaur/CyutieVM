using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes;

/// <summary>Computes a fact about a method and changes nothing.</summary>
internal interface IAnalysis<out T>
{
    T Compute(EchoCfg cfg, SsaContext ssa);
}
