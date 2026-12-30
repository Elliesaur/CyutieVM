namespace CyutieVM.Core.Protection.Mba;

/// <summary>Adds a second form of a value to its class for the sampler to choose.</summary>
internal interface IGraphExpansion
{
    int Run(EGraph.EGraph graph, int methodProgramIndex);
}
