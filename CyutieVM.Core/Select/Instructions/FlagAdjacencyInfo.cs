
namespace CyutieVM.Core.Select.Instructions;

/// <summary>Represents one conditional jump whose flag setter is not the instruction before it.</summary>
internal sealed class FlagAdjacencyInfo
{
    public required int MethodIndex { get; init; }

    /// <summary>Gets the method-local index of the jump.</summary>
    public required int JumpIndex { get; init; }

    public required int SetterIndex { get; init; }

    public override string ToString()
    {
        return $"method {MethodIndex}: jump at {JumpIndex} reads a setter at {SetterIndex}";
    }
}
