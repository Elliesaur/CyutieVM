using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Select.Sets;

/// <summary>
///     Prices a node at one instruction if the chosen set can encode it and at the machine's price if not.
/// </summary>
internal sealed class EncodingCostModel : ICostModel
{
    private const double InstructionCost = 1;

    private readonly ICostModel _machine;
    private readonly Dictionary<ENodeOp, double> _spelled;

    private EncodingCostModel(ICostModel machine, SetEncoder spelling)
    {
        _machine = machine;

        _spelled = [];
        foreach (var (idiom, op) in Isa.ExtraOperations)
            if (spelling.CanEncode(idiom))
                _spelled[op] = InstructionCost;
    }

    internal static ICostModel For(SetEncoder? spelling, FormCostTable prices)
    {
        var machine = new InstructionCountCostModel(prices);

        return spelling is null ? machine : new EncodingCostModel(machine, spelling);
    }

    /// <summary>Builds the model for extractions that do not write this program's values.</summary>
    internal static ICostModel ForOtherProgram(FormCostTable prices)
    {
        return new InstructionCountCostModel(prices);
    }

    public double NodeCost(ENode node)
    {
        return _spelled.TryGetValue(node.Op, out var one) ? one : _machine.NodeCost(node);
    }
}
