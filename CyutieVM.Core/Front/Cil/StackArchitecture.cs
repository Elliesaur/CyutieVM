using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using Echo.Code;
using Echo.ControlFlow.Construction;
using Echo.ControlFlow.Regions.Detection;
using Echo.DataFlow;
using Echo.DataFlow.Construction;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Cil;

// Echo merges the sources of every local at each revisit. This is costly on long bodies and nothing reads them. Listing
// the interface again replaces only its two variable members.
/// <summary>Describes CIL to Echo without locals or arguments so that data flow follows only the stack.</summary>
internal sealed class StackArchitecture : CilArchitecture, IArchitecture<CilInstruction>
{
    public StackArchitecture(CilMethodBody body)
        : base(body)
    {
    }

    /// <summary>Builds the data flow graph of the evaluation stack of a body whose offsets are calculated.</summary>
    public static DataFlowGraph<CilInstruction> BuildGraph(CilMethodBody body)
    {
        var architecture = new StackArchitecture(body);
        var transitioner = new CilStateTransitioner(architecture);
        var builder = new SymbolicFlowGraphBuilder<CilInstruction>(architecture, body.Instructions, transitioner);

        var ranges = body.ExceptionHandlers.ToEchoRanges().ToArray();
        var graph = builder.ConstructFlowGraph(0, ranges);
        if (ranges.Length > 0) graph.DetectExceptionHandlerRegions(ranges);

        return transitioner.DataFlowGraph;
    }

    void IArchitecture<CilInstruction>.GetReadVariables(in CilInstruction instruction, ICollection<IVariable> variablesBuffer)
    {
    }

    void IArchitecture<CilInstruction>.GetWrittenVariables(in CilInstruction instruction, ICollection<IVariable> variablesBuffer)
    {
    }
}
