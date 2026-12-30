using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Shapes the types one emission declared before anything verifies the bodies in them.</summary>
internal interface IEmissionShaping
{
    bool ReadsImage { get; }

    bool FoldsNames { get; }

    /// <summary>
    /// Shapes every body of the given types and returns the number of places where they read a key word.
    /// </summary>
    int Shape(IReadOnlyList<TypeDefinition> emitted, EnginePredicates predicates);
}
