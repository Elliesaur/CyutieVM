namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents the payload of a <c>castclass</c> or <c>isinst</c>: the target type's id.</summary>
internal sealed class CastInfo
{
    public required int TargetTypeId { get; init; }
}
