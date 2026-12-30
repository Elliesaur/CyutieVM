using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Fallbacks;

internal sealed record FallbackOutcome
{
    public required CompiledMethod Program { get; init; }

    public required IReadOnlyList<MethodDefinition> FellBack { get; init; }

    public required IReadOnlyDictionary<MethodDefinition, string> Reasons { get; init; }

    /// <summary>Gets the methods demoted by each pass.</summary>
    public required IReadOnlyList<IReadOnlyList<MethodDefinition>> Demotions { get; init; }
}
