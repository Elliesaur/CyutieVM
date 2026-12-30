namespace CyutieVM.Core.EGraph.Extraction;

internal interface ICostModel
{
    /// <summary>Gets the cost of a node without its children.</summary>
    double NodeCost(ENode node);
}
