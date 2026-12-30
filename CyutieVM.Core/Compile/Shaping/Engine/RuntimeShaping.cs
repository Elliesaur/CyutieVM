using AsmResolver.DotNet;

namespace CyutieVM.Core;

/// <summary>What a build knows about its own runtime copy. Passes read it and none changes it.</summary>
public sealed class RuntimeShaping
{
    /// <summary>Initializes a new instance of the <see cref="RuntimeShaping" /> class.</summary>
    /// <param name="keys">The build's key schedule.</param>
    /// <param name="roots">The members a written module's own code calls.</param>
    /// <param name="rootTypes">The types a written module's own code names.</param>
    /// <param name="style">How the copy is named.</param>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    public RuntimeShaping(
        KeySchedule keys,
        IReadOnlyList<MethodDefinition> roots,
        IReadOnlyList<TypeDefinition> rootTypes,
        InjectedNameStyle style)
    {
        Keys = keys ?? throw new ArgumentNullException(nameof(keys));
        Roots = roots ?? throw new ArgumentNullException(nameof(roots));
        RootTypes = rootTypes ?? throw new ArgumentNullException(nameof(rootTypes));
        Style = style;
    }

    /// <summary>Gets the key schedule every choice is derived from.</summary>
    public KeySchedule Keys { get; }

    /// <summary>Gets the members that a written module's own code calls. No pass may delete them.</summary>
    public IReadOnlyList<MethodDefinition> Roots { get; }

    /// <summary>Gets the types that a written module's own code names. No pass may fold them away.</summary>
    public IReadOnlyList<TypeDefinition> RootTypes { get; }

    /// <summary>Gets how the copy is named.</summary>
    public InjectedNameStyle Style { get; }
}
