using AsmResolver.DotNet;

namespace CyutieVM.Core;

/// <summary>Represents one transform a protection makes over the runtime copy a build injected.</summary>
public interface IProtectionStage
{
    /// <summary>Gets the name this stage is reported under.</summary>
    string Name { get; }

    /// <summary>Runs this stage over the copy.</summary>
    /// <param name="injected">The copy as the stages before this one left it.</param>
    /// <param name="shaping">What the build knows that a stage may need.</param>
    /// <returns>The copy as this pass leaves it.</returns>
    /// <exception cref="ArgumentNullException">Occurs when any argument is <c>null</c>.</exception>
    IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping);
}
