namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents what one walk of a body proved about it.</summary>
internal sealed class TypeFlowReading
{
    public required IReadOnlyDictionary<int, int> Locals { get; init; }

    public int? Returns { get; init; }

    public IReadOnlyList<TypeFlowStore> Stores { get; init; } = [];
}
