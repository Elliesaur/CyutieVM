using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.EGraph.Extraction;

internal sealed class InstructionCountCostModel : ICostModel
{
    private readonly FormCostTable _costs;

    public InstructionCountCostModel(FormCostTable costs)
    {
        _costs = costs;
    }

    public double NodeCost(ENode node)
    {
        return _costs.Of(node.Op);
    }
}
