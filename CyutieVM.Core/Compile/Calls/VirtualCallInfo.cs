namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents the slot, convention id and argument count of a <c>callvirt</c>.</summary>

internal sealed class VirtualCallInfo
{
    public required int Slot { get; init; }

    public required int ConventionId { get; init; }

    /// <summary>Gets the argument count including the receiver.</summary>
    public required int ArgCount { get; init; }
}
