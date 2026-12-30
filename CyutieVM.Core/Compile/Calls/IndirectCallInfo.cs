namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents what a <c>calli</c> needs: the shared convention and the argument count.</summary>
internal sealed class IndirectCallInfo
{
    public required int ConventionId { get; init; }

    /// <summary>Gets the argument count including the receiver.</summary>
    public required int ArgCount { get; init; }
}
