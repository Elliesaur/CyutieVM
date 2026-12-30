using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Layout;

namespace CyutieVM.Core.Compile;

/// <summary>Represents a request to compile a whole program.</summary>
internal sealed record CompileRequest
{
    /// <summary>Gets the methods of the program with the entry first.</summary>
    public required IReadOnlyList<MethodDefinition> Methods { get; init; }

    public required ElementLayout Elements { get; init; }

    /// <summary>
    ///     Gets the methods in program slot order. A <c>null</c> list means the order of <see cref="Methods" />.
    /// </summary>
    public IReadOnlyList<MethodDefinition>? SlotOrder { get; init; }

    public required IReadOnlyDictionary<int, TypeShape> TypeShapes { get; init; }

    public required IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapes { get; init; }

    public IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>>? CallGraph { get; init; }

    /// <summary>Gets the callees to emit with empty bodies.</summary>
    public IReadOnlySet<MethodDefinition>? DropFromBlob { get; init; }

    /// <summary>Gets the methods besides the entry that are entered from outside.</summary>
    public IReadOnlySet<MethodDefinition>? AdditionalEntries { get; init; }

    public IReadOnlySet<MethodDefinition>? RenamedBodyMethods { get; init; }

    /// <summary>Gets the methods of the module that no host call may target.</summary>
    public IReadOnlySet<MethodDefinition>? NeverCrossable { get; init; }

    /// <summary>Gets the methods placed at a level. Callers leave the blob to reach them.</summary>
    public IReadOnlySet<MethodDefinition>? PlacedMethods { get; init; }

    /// <summary>Gets every body of the program including those not virtualized.</summary>
    public IReadOnlyList<MethodDefinition> ReadableBodies { get; init; } = [];
}
