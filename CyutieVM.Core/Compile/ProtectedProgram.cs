using AsmResolver.DotNet;
using CyutieVM.Core.Front.AntiDebug;
using CyutieVM.Core.Compile.Regions;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Depth;
using CyutieVM.Core.Compile.Fallbacks;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Select.Instructions;

namespace CyutieVM.Core.Compile;

internal sealed class ProtectedProgram
{
    private byte[]? _file;

    public required ModuleDefinition Module { get; init; }

    public required byte[] Bytecode { get; init; }

    public required ProgramContainer Container { get; init; }

    public required int MethodsVirtualized { get; init; }

    public required CompiledMethod EntryProgram { get; init; }

    public required InjectionPlan Injection { get; init; }

    public required ExternalResolver Externals { get; init; }

    public required ConstantPool Constants { get; init; }

    public required string InjectedNamespace { get; init; }

    public required int HeapBase { get; init; }

    public required IReadOnlyList<FallbackMethod> Fallbacks { get; init; }

    public IReadOnlySet<MethodDefinition> AddedMethods { get; init; } = new HashSet<MethodDefinition>();

    public IReadOnlySet<MethodDefinition> HostShims { get; init; } = new HashSet<MethodDefinition>();

    public HeldClasses Held { get; init; }

    public IReadOnlySet<MethodDefinition> UnselectedMethods { get; init; } = new HashSet<MethodDefinition>();

    public int SecretRegions { get; init; }

    public SecretStrength? SecretStrength { get; init; }

    /// <summary>
    ///     Gets every reason the program's code may run on two threads at once. It is empty if none is found.
    /// </summary>
    public IReadOnlyList<string> ConcurrentEntry { get; init; } = [];

    public long PositionsWritten { get; init; }

    /// <summary>Gets how many places the engines beneath this one form a hidden value of the program in.</summary>
    public int FormedBelow { get; set; }

    public IReadOnlySet<long> Numbers => Engine?.Numbers ?? new HashSet<long>();

    /// <summary>Gets a description of each level beneath the outermost. The innermost comes first.</summary>
    public IReadOnlyList<string> Levels { get; internal set; } = [];

    public IReadOnlyList<string> EngineKnobs { get; set; } = [];

    /// <summary>Gets the blob address of each exported method's entry in ordinal order.</summary>
    public IReadOnlyList<int> EntryAddresses { get; init; } = [];

    public IReadOnlyList<string> InstructionSet { get; init; } = [];

    public IReadOnlyDictionary<MethodDefinition, int> MethodDepths { get; init; } =
        new Dictionary<MethodDefinition, int>();

    public IReadOnlyList<DepthRefusal> DepthRefusals { get; init; } = [];

    /// <summary>
    ///     Gets every emitted conditional jump that does not come right after the instruction that sets its flags.
    /// </summary>
    public IReadOnlyList<FlagAdjacencyInfo> FlagAdjacency { get; init; } = [];

    public EngineApis? Engine { get; init; }

    public InjectedGuardReport InjectedGuards { get; init; } =
        new() { RemovedCount = 0, RemainingRaises = [] };

    public int StaticCells { get; init; }

    public IReadOnlyDictionary<TypeDefinition, int> TypeLayout { get; init; } =
        new Dictionary<TypeDefinition, int>();

    /// <summary>
    ///     Gets the name of the type that contains the anti-debug services until the last compile moves them. It is
    ///     <c>null</c> if anti-debug is off.
    /// </summary>
    public string? AntiDebugHolder { get; init; }

    public bool WantsAntiDebug { get; init; }

    public AntiDebugInjection? AntiDebugInjected { get; set; }

    public FieldDefinition? AntiDebugTable { get; init; }

    public ParserTrickPlan? ParserTricks { get; set; }

    public CodeCopies Copies { get; set; }

    public void Write(Stream stream)
    {
        // Building the file adds to the module. It is built only once.
        _file ??= ProtectedImage.Create(
            Module, AntiDebugTable, Engine?.Reading, Engine?.NameSlots, ParserTricks);
        stream.Write(_file);
    }
}
