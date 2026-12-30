using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Regions;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Select.Instructions;

namespace CyutieVM.Core.Compile;

/// <summary>Represents everything one whole-program compile produces before the module is touched.</summary>
internal sealed record CompiledCore
{
    public required CompiledMethod EntryProgram { get; init; }

    public required ProgramContainer Container { get; init; }

    public required MeaningLiftTally Meaning { get; init; }

    public required InjectionPlan Plan { get; init; }

    /// <summary>Gets the virtualized and dissolved methods. They are erased from metadata.</summary>
    public required IReadOnlyList<MethodDefinition> VirtualizedMethods { get; init; }

    public required IReadOnlyList<MethodDefinition> FallbackMethods { get; init; }

    public required ExternalResolver Externals { get; init; }

    public required ConstantPool Constants { get; init; }

    /// <summary>Gets each exception type's raise bit by the hash of its name.</summary>
    public IReadOnlyDictionary<long, long>? FaultBits { get; init; }

    public required IReadOnlyDictionary<MethodDefinition, string> FallbackReasons { get; init; }

    /// <summary>Gets the conditional jumps whose flag setter is not the instruction before them.</summary>
    public required IReadOnlyList<FlagAdjacencyInfo> FlagAdjacency { get; init; }

    /// <summary>Gets the entry addresses of the exported methods in ordinal order.</summary>
    public required IReadOnlyList<int> EntryAddresses { get; init; }

    /// <summary>Gets which program each method of this compile was lifted as.</summary>
    public required IReadOnlyDictionary<MethodDefinition, int> ProgramPositions { get; init; }

    /// <summary>Gets the number of blob regions written under a key derived from a secret.</summary>
    public int SecretRegions { get; init; }

    public IReadOnlyDictionary<TypeDefinition, int> TypeLayout { get; init; } =
        new Dictionary<TypeDefinition, int>();
}
