using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Passes;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>The branches <see cref="IfConversion" /> replaced with straight line code in one block.</summary>
internal sealed class ConvertedDiamond
{
    internal ConvertedDiamond(Block head, IReadOnlyList<SelectedPhi> phis)
    {
        Head = head;
        Phis = phis;
    }

    public Block Head { get; }

    public IReadOnlyList<SelectedPhi> Phis { get; }

    public SelectedPhi? SelectedBy(CilInstruction store)
    {
        foreach (var phi in Phis)
            if (ReferenceEquals(phi.Store, store))
                return phi;

        return null;
    }
}
