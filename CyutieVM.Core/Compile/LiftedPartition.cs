using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile;

/// <summary>Represents what a whole module's lift decided about each of its methods.</summary>
internal sealed record LiftedPartition
{
    /// <summary>Gets the methods offered to the backend. The entry comes first.</summary>
    public required IReadOnlyList<MethodDefinition> Attempt { get; init; }

    /// <summary>Gets the methods that keep a CLR body without being attempted.</summary>
    public required IReadOnlyList<MethodDefinition> HardFallback { get; init; }

    public required IReadOnlyDictionary<MethodDefinition, string> Reasons { get; init; }

    public required IReadOnlyList<MethodDefinition> DissolvedConstructors { get; init; }

    public required IReadOnlyList<MethodDefinition> DissolvedOpenGenerics { get; init; }
}
