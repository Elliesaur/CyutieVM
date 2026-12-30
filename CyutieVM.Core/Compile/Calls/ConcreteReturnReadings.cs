using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents what the bodies of a whole program prove about their results and fields.</summary>
internal sealed class ConcreteReturnReadings
{
    /// <summary>Gets the proven concrete type of each body's result.</summary>
    public required IReadOnlyDictionary<MethodDefinition, int> ProvenTypes { get; init; }

    /// <summary>Gets the concrete type of each instance field whose writes all agree.</summary>
    public IReadOnlyDictionary<FieldDefinition, int> Fields { get; init; } = new Dictionary<FieldDefinition, int>();
}
