using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Passes.Analyses;

internal sealed class TaintResult
{
    internal TaintResult(IReadOnlySet<SsaValue> taintedValues, IReadOnlyList<CilInstruction> comparisonCandidates)
    {
        TaintedValues = taintedValues;
        ComparisonCandidates = comparisonCandidates;
    }

    public IReadOnlySet<SsaValue> TaintedValues { get; }

    /// <summary>Gets the comparison instructions with one tainted operand and one literal.</summary>
    public IReadOnlyList<CilInstruction> ComparisonCandidates { get; }
}
