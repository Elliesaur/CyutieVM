using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Lift;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>What one method's compile writes that the compiles of other methods also read or write.</summary>
internal sealed class MethodRun
{
    public MethodRun(CompileNumberings numberings, MeaningLiftTally tally, CompileReads? reads = null)
    {
        Numberings = numberings;
        Tally = tally;
        Reads = reads;
    }

    public CompileReads? Reads { get; }

    public CompileNumberings Numberings { get; }

    public MeaningLiftTally Tally { get; }

    public List<CilInstruction> InlinedSites { get; } = [];
}
