namespace CyutieVM.Core.EGraph.Extraction;

internal sealed class Extraction
{
    public required IReadOnlyDictionary<EClassId, ENode> Choices { get; init; }

    public required EClassId Root { get; init; }
}
