using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Gives every body of the injected copy that declares no region a fault of its own.</summary>
internal sealed class RuntimeRegionWrap : IProtectionStage
{
    private readonly bool _sparesChains;

    /// <summary>Initializes a new instance of the <see cref="RuntimeRegionWrap" /> class.</summary>
    /// <param name="sparesChains">Whether a body that ends in a call of the engine is left without a region.</param>
    public RuntimeRegionWrap(bool sparesChains = false)
    {
        _sparesChains = sparesChains;
    }

    public string Name => "region wrap";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        var engine = _sparesChains ? TailCalls.Engine(injected) : null;
        foreach (var type in injected.SelfAndNested())
            BodyRegionWrap.Wrap(engine is null ? type.Methods : type.Methods.Where(method => !TailCalls.Chains(method, engine)));

        return injected;
    }
}
