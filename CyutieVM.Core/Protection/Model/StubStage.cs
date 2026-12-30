using AsmResolver.DotNet;

namespace CyutieVM.Core.Protection.Model;

/// <summary>A stage that only has a name to check a plan against.</summary>
internal sealed class StubStage : IProtectionStage
{
    public StubStage(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        throw new NotSupportedException($"The stage '{Name}' is a description and runs nothing.");
    }
}
