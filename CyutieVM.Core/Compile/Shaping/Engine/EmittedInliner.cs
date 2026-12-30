using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class EmittedInliner : IProtectionStage
{
    private readonly EnginePredicates _predicates;

    public EmittedInliner(EnginePredicates predicates)
    {
        _predicates = predicates;
    }

    public string Name => "engine inliner";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        RuntimeInliner.InlineLeaves(injected, _predicates.NoInline);

        return injected;
    }
}
