using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Front.Generics;

namespace CyutieVM.Core.Compile;

/// <summary>The settings of one whole program compile that are fixed before the first body is lowered.</summary>
internal sealed record ProgramPass
{
    /// <summary>Gets every method with a slot in the blob with the owned ones first.</summary>
    public required IReadOnlyList<MethodDefinition> Bodies { get; init; }

    public required int OwnedCount { get; init; }

    /// <summary>Gets whether a method this pass cannot compile is demoted.</summary>
    public required bool TagFailures { get; init; }

    public required CalleeResolution Callees { get; init; }

    public required IReadOnlySet<int> AdditionalEntryIndices { get; init; }

    public required IReadOnlyDictionary<MethodDefinition, Instantiation> CloneInstantiations { get; init; }

    /// <summary>Gets the inlining policy. It is <c>null</c> if this pass inlines nothing.</summary>
    public required InlinePolicy? Inlining { get; init; }

    /// <summary>Gets the slots that have no compiled code because their method is kept as CLR code.</summary>
    public required IReadOnlySet<int> Holes { get; init; }
}
